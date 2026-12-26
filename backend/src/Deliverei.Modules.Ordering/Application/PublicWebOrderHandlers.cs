using Deliverei.Infrastructure.Audit;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Security;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.Modules.Ordering.Domain;
using Deliverei.Modules.Storefront.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Ordering.Application;

/// POST /public/stores/{slug}/orders [I] (06 §6.19; ADR-0044, ADR-0045, ADR-0046). O tenant vem do slug, resolvido no
/// servidor; o idempotência é anônima, com escopo `(tenant, key)`. Ordem das barreiras: campo-isca → estado da página →
/// Turnstile → modalidade → seção (`orderType`) → forma de pagamento → pedidos pendentes por telefone e IP → carrinho
/// recalculado → gravação. `MARMITA` confere o carrinho contra o cardápio do dia da página; `A_LA_CARTE` (EP-003 fatia 5)
/// contra o cardápio fixo, só com o que vende no site e pelo preço de site.
internal sealed class PlaceWebOrderHandler(
    AppDbContext db,
    ITenantContext tenant,
    IStorefrontGate storefront,
    ITenantSettingsReader settings,
    ITurnstileVerifier turnstile,
    IClientIpHasher ipHasher,
    ISecretHasher hasher,
    ITrackingTokenIssuer trackingTokens,
    WebOrderSubmitter submitter,
    IDeliveryQuoteRedeemer quotes,
    IFixedMenuReader fixedMenu,
    TimeProvider time) : ICommandHandler<PlaceWebOrderCommand, PlacedWebOrderDto>, IPublicHandler
{
    /// ADR-0045 item 13.
    public const int MaxPendingPerPhone = 2;
    public const int MaxPendingPerIp = 3;

    public async Task<PlacedWebOrderDto> HandleAsync(PlaceWebOrderCommand command, CancellationToken cancellationToken)
    {
        var request = command.Request;
        if (!string.IsNullOrEmpty(request.Website))
        {
            // Campo-isca preenchido: robô. 400 sem detalhes (ADR-0045 item 13).
            throw new BusinessException(ErrorCodes.MalformedRequest);
        }

        var store = await storefront.GetAsync(cancellationToken);
        if (store.Status != StoreStatus.Open || store.BusinessDate is not { } businessDate)
        {
            throw StoreErrors.Unavailable(store.Status);
        }

        var captcha = command.Preparation?.Captcha ?? await turnstile.VerifyAsync(command.TurnstileToken, command.ClientIp, cancellationToken);
        if (captcha == TurnstileOutcome.Failed)
        {
            throw new BusinessException(ErrorCodes.CaptchaFailed);
        }

        if (request.FulfillmentType == FulfillmentType.Delivery && !store.DeliveryAvailable)
        {
            // Entrega pausada ou sem o que o ADR-0048 exige (ponto confirmado, preço por km, provedor): só retirada.
            throw new BusinessException(ErrorCodes.DeliveryUnavailable);
        }

        if (request.FulfillmentType == FulfillmentType.Pickup && !store.PickupAvailable)
        {
            throw BusinessException.Validation("fulfillmentType", "Este restaurante não faz retirada pela página.");
        }

        // Seção da página (EP-003 Q-317): o restaurante vende marmita, a lanchonete o cardápio fixo, e com os dois
        // comportamentos as duas, um tipo por pedido.
        var orderType = request.EffectiveOrderType;
        if (!store.OfferedSections.Contains(orderType == OrderType.ALaCarte ? StoreSection.ALaCarte : StoreSection.Marmita))
        {
            throw BusinessException.Validation("orderType", orderType == OrderType.ALaCarte
                ? "Esta página não vende o cardápio da lanchonete."
                : "Esta página não vende marmitas.");
        }

        var method = UpperSnakeEnumConverter<ExpectedPaymentMethod>.ToText(request.ExpectedPaymentMethod);
        if (!(await settings.GetAsync(cancellationToken)).EnabledPaymentMethods.Contains(method))
        {
            throw new BusinessException(ErrorCodes.PaymentMethodDisabled);
        }

        var phone = BrazilianPhone.Normalize(request.CustomerPhone)
            ?? throw BusinessException.Validation("customerPhone", BrazilianPhone.Message);
        var now = time.GetUtcNow();
        var ipHash = ipHasher.Hash(command.ClientIp, now);
        await EnsurePendingLimitsAsync(phone, ipHash, now, cancellationToken);

        // Marmita: o cardápio do dia da página (sem ele, `MenuNotFound`). À la carte: o cardápio fixo, sem data.
        var menu = orderType == OrderType.ALaCarte
            ? null
            : await storefront.GetMenuAsync(businessDate, cancellationToken)
                ?? throw new BusinessException(
                    ErrorCodes.MenuNotFound, "O cardápio de hoje ainda não foi publicado.",
                    new Dictionary<string, object?> { ["menuType"] = "MARMITA", ["businessDate"] = businessDate });
        // Entrega: a taxa é a da cotação que o cliente viu, conferida aqui (ADR-0048 item 10). Taxa mudada → 409 com a nova.
        var deliveryFee = Money.Zero;
        DeliveryPricing? pricing = null;
        DeliveryAddressDto? address = null;
        if (request.FulfillmentType == FulfillmentType.Delivery && request.DeliveryAddress is { } input)
        {
            var redeemed = command.Preparation is { QuoteChecked: true } prepared
                ? prepared.Quote ?? throw prepared.QuoteError!
                : await quotes.RedeemAsync(request.DeliveryQuoteId, ToAddress(input), cancellationToken);
            deliveryFee = redeemed.DeliveryFee;
            pricing = redeemed.FeeMode == DeliveryFeeMode.Distance
                ? new DeliveryPricing(DeliveryFeeSource.Distance, redeemed.DistanceMeters, redeemed.PricePerKm, redeemed.MinimumFee)
                : new DeliveryPricing(DeliveryFeeSource.FixedDefault);
            address = new DeliveryAddressDto(
                input.Street.Trim(), Clean(input.Number), Clean(input.Complement), Clean(input.Neighborhood), Clean(input.Reference),
                input.ZipCode, Clean(input.City), Clean(input.State)?.ToUpperInvariant());
        }

        var items = request.Items.Select(ToOrderItem).ToList();
        var cart = menu is not null
            ? WebOrderCart.Price(request.Items, menu, deliveryFee)
            : WebOrderCart.PriceFixedMenu(items, await fixedMenu.LoadAsync(cancellationToken), businessDate, deliveryFee);
        if (cart.Items.Any(i => !i.Available) || cart.TotalAmount != request.ExpectedTotal)
        {
            throw new BusinessException(ErrorCodes.CartChanged, extensions: new Dictionary<string, object?> { ["cart"] = cart });
        }

        var order = await submitter.SubmitAsync(
            new SubmitWebOrderCommand(
                request.FulfillmentType, request.CustomerName.Trim(), phone, address, deliveryFee, Clean(request.Notes),
                items,
                request.ExpectedPaymentMethod, request.ChangeFor,
                captcha == TurnstileOutcome.Unavailable ? WebOrderRiskFlag.CaptchaUnavailable : null,
                pricing,
                orderType),
            cancellationToken);

        // O pedido gravado precisa ter exatamente o total e a taxa que o cliente confirmou (ADR-0044 item 21): o carrinho
        // da página e o resolvedor de itens do pedido são cálculos separados, e uma divergência entre eles nunca vira venda.
        if (order.TotalAmount != cart.TotalAmount || order.DeliveryFee != deliveryFee || order.ItemsTotal != cart.ItemsTotal)
        {
            throw new BusinessException(ErrorCodes.CartChanged, extensions: new Dictionary<string, object?> { ["cart"] = cart });
        }

        var tenantId = tenant.TenantId!.Value;
        // Derivado do pedido (ADR-0047): o reenvio idempotente recalcula o mesmo token, que não fica guardado em claro.
        var token = trackingTokens.For(tenantId, order.Id);
        var tracking = OrderTrackingToken.Issue(hasher.Hash(token), tenantId, order.Id, now);
        db.Add(tracking);
        db.Add(WebOrderIntake.Record(order.Id, tenantId, ipHash, now));

        return new PlacedWebOrderDto(
            token, tracking.ExpiresAt, order.AcceptanceStatus, order.AcceptanceDeadline!.Value, order.ItemsTotal, order.DeliveryFee, order.TotalAmount)
        {
            OrderId = order.Id,
        };
    }

    /// No máximo 2 pedidos aguardando aceite por telefone e 3 por IP, por tenant (ADR-0045 item 13). A trava por telefone
    /// e por IP serializa dois envios simultâneos do mesmo cliente, para os dois não passarem pela contagem.
    private async Task EnsurePendingLimitsAsync(string phone, string ipHash, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var tenantId = tenant.TenantId!.Value;
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"web-order-phone:" + tenantId + ":" + phone}, 0))", cancellationToken);
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"web-order-ip:" + tenantId + ":" + ipHash}, 0))", cancellationToken);

        var pending = db.Set<Order>().Where(o => o.AcceptanceStatus == AcceptanceStatus.AwaitingAcceptance && o.AcceptanceDeadline > now);
        if (await pending.CountAsync(o => o.CustomerPhone == phone, cancellationToken) >= MaxPendingPerPhone
            || await pending.CountAsync(o => db.Set<WebOrderIntake>().Any(i => i.OrderId == o.Id && i.IpHash == ipHash), cancellationToken) >= MaxPendingPerIp)
        {
            throw new BusinessException(ErrorCodes.TooManyPendingOrders);
        }
    }

    internal static PublicAddressInput ToAddress(PublicDeliveryAddressInput input) =>
        new(input.Street, input.Number, input.Complement, input.Neighborhood, input.City, input.ZipCode, input.Reference, input.State);

    internal static OrderItemInput ToOrderItem(PublicOrderItemInput i) => new(
        i.ItemKind, null, i.MarmitaSizeId, i.ProductId, i.Quantity, i.MainDishProductIds, i.SideDishProductIds, Clean(i.Notes),
        i.Addons?.Select(a => new AddonInput(a.ProductId, a.Quantity, null)).ToList(),
        DishId: i.DishId,
        DishSizeId: i.DishSizeId,
        BeverageSizeId: i.BeverageSizeId,
        BeverageFlavorId: i.BeverageFlavorId,
        ComboId: i.ComboId,
        GroupAddons: i.GroupAddons?.Select(a => new GroupAddonInput(a.AddonOptionId, a.Quantity)).ToList(),
        Parts: i.Parts?.Select(p => new ComboPartInput(
            p.ComboComponentId, p.BeverageFlavorId, Clean(p.Notes), p.GroupAddons?.Select(a => new GroupAddonInput(a.AddonOptionId, a.Quantity)).ToList())).ToList());

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// Pré-checagens do envio fora da transação (07 §7.4): o `IdempotencyFilter` chama pela rota pública depois de conferir
/// que não é reenvio. Página fora de `OPEN` ou campo-isca → nada (o handler responde o erro sem gastar o Turnstile nem o
/// mapa). Só os erros de negócio da cotação são guardados; os demais seguem como antes.
internal sealed class PrepareWebOrderQueryHandler(IStorefrontGate storefront, ITurnstileVerifier turnstile, IDeliveryQuoteRedeemer quotes)
    : IQueryHandler<PrepareWebOrderQuery, WebOrderPreparation>, IPublicHandler
{
    public async Task<WebOrderPreparation> HandleAsync(PrepareWebOrderQuery query, CancellationToken cancellationToken)
    {
        var request = query.Request;
        if (!string.IsNullOrEmpty(request.Website))
        {
            return WebOrderPreparation.None;
        }

        var store = await storefront.GetAsync(cancellationToken);
        if (store.Status != StoreStatus.Open)
        {
            return WebOrderPreparation.None;
        }

        var captcha = await turnstile.VerifyAsync(query.TurnstileToken, query.ClientIp, cancellationToken);
        if (captcha == TurnstileOutcome.Failed || request.FulfillmentType != FulfillmentType.Delivery || !store.DeliveryAvailable
            || request.DeliveryAddress is not { } input || request.DeliveryQuoteId is null)
        {
            return new WebOrderPreparation(captcha, null, null);
        }

        try
        {
            return new WebOrderPreparation(captcha, await quotes.RedeemAsync(request.DeliveryQuoteId, PlaceWebOrderHandler.ToAddress(input), cancellationToken), null);
        }
        catch (BusinessException ex)
        {
            return new WebOrderPreparation(captcha, null, ex);
        }
    }
}

/// Reenvio do `POST /public/stores/{slug}/orders`: o `trackingToken` não fica no corpo guardado (ADR-0047, só o hash) e é
/// recalculado a partir do pedido (`resource_id`), no tenant da sessão.
internal sealed class TrackingTokenReplaySource(ITrackingTokenIssuer tokens) : Deliverei.Infrastructure.Idempotency.IReplaySecretSource
{
    public const string TrackingTokenField = "trackingToken";

    public string Field => TrackingTokenField;

    public string Recreate(Guid tenantId, Guid resourceId) => tokens.For(tenantId, resourceId);
}
