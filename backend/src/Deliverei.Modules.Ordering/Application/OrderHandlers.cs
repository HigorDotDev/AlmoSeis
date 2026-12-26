using System.Text.Json;
using Deliverei.Infrastructure.Audit;
using Deliverei.Infrastructure.Concurrency;
using Deliverei.Infrastructure.Observability;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Persistence.Entities;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Closing.Contracts;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.Modules.Ordering.Domain;
using Deliverei.Modules.Catalog.Contracts;
using Deliverei.Modules.Storefront.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using Deliverei.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Ordering.Application;

/// POST /orders [I] (06 §6.9).
internal sealed class CreateOrderHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    IBusinessDayReader businessDays,
    ITenantSettingsReader settings,
    ITenantModules modules,
    OrderItemResolver items,
    CustomerResolver customers,
    OrderNumberGenerator numbers,
    IAuditWriter audit,
    OrderDtoBuilder dtos,
    IUnitOfWork unitOfWork,
    DelivereiMetrics metrics,
    TimeProvider time) : ICommandHandler<CreateOrderCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(CreateOrderCommand command, CancellationToken cancellationToken)
    {
        // Modalidade de um módulo ausente → 403 ModuleNotEnabled, antes do expediente (ADR-0054 item 14).
        await modules.EnsureAsync(OrderRules.ModuleOf(command.OrderType, command.FulfillmentType), cancellationToken);
        var day = await businessDays.GetOpenAsync(cancellationToken) ?? throw new BusinessException(ErrorCodes.BusinessDayRequired);
        var config = await settings.GetAsync(cancellationToken);

        // Taxa nula = padrão (só em entrega). Na criação, quem cria (`orders.create`) digita a taxa que quiser, com
        // auditoria do valor (Q-315, ADR-0021 complementado); alterá-la depois exige `orders.delivery-fee.edit` (PATCH).
        var fee = command.FulfillmentType == FulfillmentType.Delivery
            ? command.DeliveryFee ?? config.DefaultDeliveryFee
            : command.DeliveryFee ?? Money.Zero;

        // Forma prevista dentro das formas habilitadas (ADR-0059 item 5). Não cria pagamento (item 8).
        if (command.ExpectedPaymentMethod is { } method
            && !config.EnabledPaymentMethods.Contains(UpperSnakeEnumConverter<ExpectedPaymentMethod>.ToText(method)))
        {
            throw new BusinessException(ErrorCodes.PaymentMethodDisabled);
        }

        var weighings = OrderRules.Weighings(command.Weighings ?? [], config.KiloPricePerKg);
        var resolvedItems = await items.ResolveAsync(command.Items, new ItemResolution(day.BusinessDate, PriceList.Counter, command.OrderType), cancellationToken);
        var customer = await customers.ResolveAsync(command, cancellationToken);
        var number = await numbers.NextAsync(day.BusinessDate, cancellationToken);
        await OrderRules.EnsureTabNumberFreeAsync(db, day.Id, command.TabNumber, null, cancellationToken);

        var feeSource = command.FulfillmentType == FulfillmentType.Delivery
            ? fee == config.DefaultDeliveryFee ? DeliveryFeeSource.FixedDefault : DeliveryFeeSource.Manual
            : (DeliveryFeeSource?)null;
        var order = Order.Create(
            ids.New(), tenant.TenantId!.Value,
            new NewOrder(
                command.OrderType, command.FulfillmentType, customer.CustomerId, customer.Name, customer.Phone, customer.Address, fee,
                command.TableLabel, command.TabNumber, command.Notes, resolvedItems, weighings,
                feeSource is { } source ? new DeliveryPricing(source) : null,
                command.ExpectedPaymentMethod, command.ChangeFor),
            day.Id, day.BusinessDate, number, tenant.EmployeeId!.Value, ids.New, time.GetUtcNow());
        db.Add(order);

        // Sem telefone nem endereço (ADR-0024). A taxa digitada (MANUAL) vai com a padrão do momento, para a revisão
        // do R-304 (taxa errada) mostrar "digitou 7,00; a padrão era 5,00".
        audit.Add("OrderCreated", order.SyncEntityType, order.Id, order.Id, after: new
        {
            order.OrderNumber,
            orderType = UpperSnakeEnumConverter<OrderType>.ToText(order.OrderType),
            fulfillmentType = UpperSnakeEnumConverter<FulfillmentType>.ToText(order.FulfillmentType),
            itemCount = order.Items.Count,
            weighingCount = order.Weighings.Count,
            deliveryFee = order.DeliveryFee.ToString(),
            deliveryFeeSource = feeSource is { } s ? UpperSnakeEnumConverter<DeliveryFeeSource>.ToText(s) : null,
            defaultDeliveryFee = feeSource == DeliveryFeeSource.Manual ? config.DefaultDeliveryFee.ToString() : null,
            expectedPaymentMethod = order.ExpectedPaymentMethod is { } m ? UpperSnakeEnumConverter<ExpectedPaymentMethod>.ToText(m) : null,
            changeFor = order.ChangeFor?.ToString(),
            totalAmount = order.TotalAmount.ToString(),
            order.CustomerId,
        });
        OrderRules.CountCreated(unitOfWork, metrics, order);
        return await dtos.BuildAsync(order, cancellationToken);
    }
}

/// PATCH /orders/{id} [M].
internal sealed class UpdateOrderHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    IConcurrencyContext concurrency,
    IBusinessDayReader businessDays,
    ITenantSettingsReader settings,
    ITenantModules modules,
    IPermissionChecker permissions,
    IAuditWriter audit,
    OrderDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<UpdateOrderCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(UpdateOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await OrderRules.LoadAsync(db, command.OrderId, cancellationToken);
        var c = command.Changes;

        // Trocar o atendimento muda o módulo no à la carte (DINE_IN → A_LA_CARTE; DELIVERY/PICKUP → DELIVERY): o novo
        // atendimento exige o módulo dele, como na criação (ADR-0054 item 14, ADR-0058 item 1), antes do If-Match.
        if (c.FulfillmentType.HasValue && c.FulfillmentType.Value != order.FulfillmentType)
        {
            await modules.EnsureAsync(OrderRules.ModuleOf(order.OrderType, c.FulfillmentType.Value), cancellationToken);
        }

        order.EnsureVersion(concurrency.ExpectedVersion);
        await businessDays.EnsureNotClosedAsync(order.BusinessDayId, cancellationToken); // ADR-0065

        var config = await settings.GetAsync(cancellationToken);
        var defaultFee = config.DefaultDeliveryFee;
        if (c.DeliveryFee.HasValue && c.DeliveryFee.Value != order.DeliveryFee)
        {
            OrderRules.EnsureCanSetDeliveryFee(permissions, c.DeliveryFee.Value, defaultFee);
        }

        // Forma prevista trocada: dentro das formas habilitadas, como na criação (ADR-0059 item 5; revisão de
        // 2026-11-23, I1). A forma que já estava no pedido não é conferida de novo.
        if (c.ExpectedPaymentMethod is { HasValue: true, Value: { } method } && method != order.ExpectedPaymentMethod
            && !config.EnabledPaymentMethods.Contains(UpperSnakeEnumConverter<ExpectedPaymentMethod>.ToText(method)))
        {
            throw new BusinessException(ErrorCodes.PaymentMethodDisabled);
        }

        // Mesmo formato do POST /orders (06 §6.9): o telefone brasileiro é gravado normalizado.
        var phone = c.CustomerPhone is { HasValue: true, Value: { } typed }
            ? new Optional<string?>(OrderingFormats.NormalizePhone(typed))
            : c.CustomerPhone;

        if (c.TabNumber.HasValue && c.TabNumber.Value != order.TabNumber)
        {
            await OrderRules.EnsureTabNumberFreeAsync(db, order.BusinessDayId, c.TabNumber.Value, order.Id, cancellationToken);
        }

        var before = Details(order);
        var version = order.Version;
        order.UpdateDetails(
            new OrderDetailsChanges(
                c.CustomerName, phone, c.FulfillmentType, c.DeliveryAddress, c.DeliveryFee, c.TableLabel, c.TabNumber, c.Notes,
                c.ExpectedPaymentMethod, c.ChangeFor),
            defaultFee, tenant.EmployeeId!.Value, ids.New, time.GetUtcNow());

        if (order.Version != version)
        {
            audit.Add("OrderDetailsUpdated", order.SyncEntityType, order.Id, order.Id, before, Details(order));
        }

        return await dtos.BuildAsync(order, cancellationToken);
    }

    // Sem telefone nem endereço na auditoria (ADR-0024). Forma prevista e "troco para" com o antes/depois (I1).
    private static object Details(Order o) => new
    {
        fulfillmentType = UpperSnakeEnumConverter<FulfillmentType>.ToText(o.FulfillmentType),
        deliveryFee = o.DeliveryFee.ToString(),
        expectedPaymentMethod = o.ExpectedPaymentMethod is { } m ? UpperSnakeEnumConverter<ExpectedPaymentMethod>.ToText(m) : null,
        changeFor = o.ChangeFor?.ToString(),
        o.TableLabel,
        o.TabNumber,
        o.Notes,
        totalAmount = o.TotalAmount.ToString(),
    };
}

/// POST /orders/{id}/items [I][M].
internal sealed class AddOrderItemsHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    IConcurrencyContext concurrency,
    IBusinessDayReader businessDays,
    OrderItemResolver resolver,
    IAuditWriter audit,
    OrderDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<AddOrderItemsCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(AddOrderItemsCommand command, CancellationToken cancellationToken)
    {
        var order = await OrderRules.LoadForEditAsync(db, businessDays, concurrency, command.OrderId, cancellationToken);

        // O cardápio é o da data do pedido, não o de hoje; a tabela de preço é a do pedido (ADR-0057 item 8, Q-309).
        var specs = await resolver.ResolveAsync(
            command.Request.Items, new ItemResolution(order.BusinessDate, order.PriceList, order.OrderType, order.Items), cancellationToken);
        var added = order.AddItems(specs, tenant.EmployeeId!.Value, ids.New, time.GetUtcNow());

        foreach (var item in added)
        {
            audit.Add("OrderItemAdded", order.SyncEntityType, order.Id, order.Id, after: new
            {
                itemId = item.Id, name = item.DisplayName, item.Quantity, lineTotal = item.LineTotal.ToString(), orderTotal = order.TotalAmount.ToString(),
            });
        }

        return await dtos.BuildAsync(order, cancellationToken);
    }
}

/// PATCH /orders/{id}/items/{itemId} [M].
internal sealed class UpdateOrderItemHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    IConcurrencyContext concurrency,
    IBusinessDayReader businessDays,
    IAuditWriter audit,
    OrderDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<UpdateOrderItemCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(UpdateOrderItemCommand command, CancellationToken cancellationToken)
    {
        var order = await OrderRules.LoadForEditAsync(db, businessDays, concurrency, command.OrderId, cancellationToken);

        var item = order.Items.SingleOrDefault(i => i.Id == command.ItemId) ?? throw new NotFoundException("ORDER_ITEM", command.ItemId);
        var before = new { itemId = item.Id, name = item.DisplayName, item.Quantity, item.Notes, lineTotal = item.LineTotal.ToString(), orderTotal = order.TotalAmount.ToString() };
        var version = order.Version;
        order.ChangeItem(command.ItemId, command.Changes.Quantity, command.Changes.Notes, tenant.EmployeeId!.Value, ids.New, time.GetUtcNow());

        if (order.Version != version)
        {
            audit.Add("OrderItemChanged", order.SyncEntityType, order.Id, order.Id, before, new
            {
                itemId = item.Id, name = item.DisplayName, item.Quantity, item.Notes, lineTotal = item.LineTotal.ToString(), orderTotal = order.TotalAmount.ToString(),
            });
        }

        return await dtos.BuildAsync(order, cancellationToken);
    }
}

/// DELETE /orders/{id}/items/{itemId} [M].
internal sealed class RemoveOrderItemHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    IConcurrencyContext concurrency,
    IBusinessDayReader businessDays,
    IAuditWriter audit,
    OrderDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<RemoveOrderItemCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(RemoveOrderItemCommand command, CancellationToken cancellationToken)
    {
        var order = await OrderRules.LoadForEditAsync(db, businessDays, concurrency, command.OrderId, cancellationToken);

        var item = order.Items.SingleOrDefault(i => i.Id == command.ItemId) ?? throw new NotFoundException("ORDER_ITEM", command.ItemId);
        order.RemoveItem(command.ItemId, tenant.EmployeeId!.Value, ids.New, time.GetUtcNow());

        audit.Add("OrderItemRemoved", order.SyncEntityType, order.Id, order.Id,
            before: new { itemId = item.Id, name = item.DisplayName, item.Quantity, lineTotal = item.LineTotal.ToString() },
            after: new { orderTotal = order.TotalAmount.ToString() });
        return await dtos.BuildAsync(order, cancellationToken);
    }
}

/// POST /orders/{id}/weighings [I][M]: preço/kg vigente agora (snapshot, RN-006.3).
internal sealed class AddWeighingsHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    IConcurrencyContext concurrency,
    IBusinessDayReader businessDays,
    ITenantSettingsReader settings,
    IAuditWriter audit,
    OrderDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<AddWeighingsCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(AddWeighingsCommand command, CancellationToken cancellationToken)
    {
        var order = await OrderRules.LoadForEditAsync(db, businessDays, concurrency, command.OrderId, cancellationToken);

        if (command.Request.Weighings.Count == 0)
        {
            throw BusinessException.Validation("weighings", "Informe pelo menos uma pesagem.");
        }

        var weighings = OrderRules.Weighings(command.Request.Weighings, (await settings.GetAsync(cancellationToken)).KiloPricePerKg);
        var added = order.AddWeighings(weighings, tenant.EmployeeId!.Value, ids.New, time.GetUtcNow());

        foreach (var w in added)
        {
            audit.Add("WeighingAdded", order.SyncEntityType, order.Id, order.Id, after: new
            {
                weighingId = w.Id, weightGrams = w.WeightGrams.Value, pricePerKg = w.PricePerKg.ToString(), amount = w.Amount.ToString(), orderTotal = order.TotalAmount.ToString(),
            });
        }

        return await dtos.BuildAsync(order, cancellationToken);
    }
}

/// DELETE /orders/{id}/weighings/{weighingId} [M].
internal sealed class RemoveWeighingHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    IConcurrencyContext concurrency,
    IBusinessDayReader businessDays,
    IAuditWriter audit,
    OrderDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<RemoveWeighingCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(RemoveWeighingCommand command, CancellationToken cancellationToken)
    {
        var order = await OrderRules.LoadForEditAsync(db, businessDays, concurrency, command.OrderId, cancellationToken);

        order.RemoveWeighing(command.WeighingId, tenant.EmployeeId!.Value, ids.New, time.GetUtcNow());
        var w = order.Weighings.Single(x => x.Id == command.WeighingId);
        audit.Add("WeighingRemoved", order.SyncEntityType, order.Id, order.Id,
            before: new { weighingId = w.Id, weightGrams = w.WeightGrams.Value, amount = w.Amount.ToString() },
            after: new { orderTotal = order.TotalAmount.ToString() });
        return await dtos.BuildAsync(order, cancellationToken);
    }
}

/// PATCH /orders/{id}/status [M].
internal sealed class ChangeProductionStatusHandler(
    AppDbContext db,
    IConcurrencyContext concurrency,
    IBusinessDayReader businessDays,
    IAuditWriter audit,
    OrderDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<ChangeProductionStatusCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(ChangeProductionStatusCommand command, CancellationToken cancellationToken)
    {
        var order = await OrderRules.LoadForEditAsync(db, businessDays, concurrency, command.OrderId, cancellationToken);

        var from = order.ProductionStatus;
        order.ChangeProductionStatus(command.Request.ProductionStatus, time.GetUtcNow());
        if (order.ProductionStatus != from)
        {
            audit.Add("ProductionStatusChanged", order.SyncEntityType, order.Id, order.Id,
                before: new { productionStatus = Text(from) }, after: new { productionStatus = Text(order.ProductionStatus) });
        }

        return await dtos.BuildAsync(order, cancellationToken);
    }

    private static string? Text(ProductionStatus? status) => status is { } s ? UpperSnakeEnumConverter<ProductionStatus>.ToText(s) : null;
}

/// POST /orders/{id}/cancel [M] (ADR-0022).
internal sealed class CancelOrderHandler(
    AppDbContext db,
    ITenantContext tenant,
    IIdGenerator ids,
    IConcurrencyContext concurrency,
    IBusinessDayReader businessDays,
    IAuditWriter audit,
    OrderDtoBuilder dtos,
    TimeProvider time) : ICommandHandler<CancelOrderCommand, OrderDto>
{
    public async Task<OrderDto> HandleAsync(CancelOrderCommand command, CancellationToken cancellationToken)
    {
        var order = await OrderRules.LoadForEditAsync(db, businessDays, concurrency, command.OrderId, cancellationToken);

        order.Cancel(command.Request.Reason, tenant.EmployeeId!.Value, ids.New, time.GetUtcNow());
        audit.Add("OrderCanceled", order.SyncEntityType, order.Id, order.Id,
            before: new { cancellationStatus = "ACTIVE", totalAmount = order.TotalAmount.ToString() },
            after: new { cancellationStatus = "CANCELED", reason = order.CancellationReason });
        return await dtos.BuildAsync(order, cancellationToken);
    }
}

internal sealed class GetOrderQueryHandler(AppDbContext db, OrderDtoBuilder dtos) : IQueryHandler<GetOrderQuery, OrderDto>
{
    public async Task<OrderDto> HandleAsync(GetOrderQuery query, CancellationToken cancellationToken)
    {
        var order = await db.Set<Order>().AsNoTracking()
            .Include(o => o.Items).ThenInclude(i => i.Components)
            .Include(o => o.Weighings)
            .AsSplitQuery()
            .SingleOrDefaultAsync(o => o.Id == query.OrderId, cancellationToken)
            ?? throw new NotFoundException("ORDER", query.OrderId);
        return await dtos.BuildAsync(order, cancellationToken);
    }
}

/// `current` do 409 nas rotas [M] de pedido. O entregador não lê pedidos (ADR-0067): recebe o conflito sem o `current`.
internal sealed class OrderCurrentReader(IQueryHandler<GetOrderQuery, OrderDto> query, IPermissionChecker permissions) : ICurrentResourceReader
{
    public string EntityType => "ORDER";

    public async Task<IVersionedDto?> ReadAsync(Guid entityId, CancellationToken cancellationToken) =>
        permissions.Has(Permissions.Orders.View) ? await query.HandleAsync(new GetOrderQuery(entityId), cancellationToken) : null;
}

/// GET /orders: padrão = expediente aberto; `allDays` ignora o expediente. Mais recentes primeiro (id UUID v7).
/// `acceptanceStatus` (padrão `ACCEPTED`): a lista comum nunca mistura pedido do site não aceito (ADR-0046 item 4);
/// a faixa "Novos do site" usa `acceptanceStatus=AWAITING_ACCEPTANCE`.
internal sealed class ListOrdersQueryHandler(AppDbContext db, IBusinessDayReader businessDays, AlertCounter alerts, IDeliveryCodePolicy codes)
    : IQueryHandler<ListOrdersQuery, PageDto<OrderSummaryDto>>
{
    public async Task<PageDto<OrderSummaryDto>> HandleAsync(ListOrdersQuery query, CancellationToken cancellationToken)
    {
        Paging.EnsureLimit(query.Limit);
        var orders = db.Set<Order>().AsNoTracking();

        if (!query.AllDays)
        {
            var dayId = query.BusinessDayId ?? (await businessDays.GetOpenAsync(cancellationToken))?.Id;
            if (dayId is null)
            {
                return new PageDto<OrderSummaryDto>([], null);
            }

            orders = orders.Where(o => o.BusinessDayId == dayId);
        }

        orders = orders.Where(o => o.AcceptanceStatus == query.AcceptanceStatus);

        if (query.OrderType is { } type)
        {
            orders = orders.Where(o => o.OrderType == type);
        }

        if (query.IsPaid is { } isPaid)
        {
            orders = orders.Where(o => o.IsPaid == isPaid);
        }

        if (query.CancellationStatus is { } cancellation)
        {
            orders = orders.Where(o => o.CancellationStatus == cancellation);
        }

        if (query.ProductionStatus is { } production)
        {
            orders = orders.Where(o => o.ProductionStatus == production);
        }

        if (query.CustomerId is { } customerId)
        {
            orders = orders.Where(o => o.CustomerId == customerId);
        }

        // Aba Delivery (ADR-0059 item 10): `fulfillmentType=DELIVERY&fulfillmentType=PICKUP`, do telefone e do site.
        if (query.FulfillmentTypes is { Count: > 0 } fulfillmentTypes)
        {
            var types = fulfillmentTypes.Distinct().ToArray();
            orders = orders.Where(o => types.Contains(o.FulfillmentType));
        }

        // Nulo em entrega/retirada aceita = `PENDING` (pedido da versão anterior da API, 05 §5.17 0003).
        if (query.FulfillmentStatus is { } fulfillmentStatus)
        {
            orders = fulfillmentStatus == FulfillmentStatus.Pending
                ? orders.Where(o => o.FulfillmentType != FulfillmentType.DineIn
                    && (o.FulfillmentStatus == FulfillmentStatus.Pending || o.FulfillmentStatus == null))
                : orders.Where(o => o.FulfillmentStatus == fulfillmentStatus);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{Paging.EscapeLike(query.Search.Trim())}%";
            orders = orders.Where(o => EF.Functions.ILike(o.CustomerName ?? "", pattern, "\\")
                || EF.Functions.ILike(o.TableLabel ?? "", pattern, "\\") || EF.Functions.ILike(o.TabNumber ?? "", pattern, "\\"));
        }

        if (query.Cursor is { } cursor)
        {
            var after = Paging.DecodeCursor(cursor);
            orders = orders.Where(o => o.Id.CompareTo(after) < 0);
        }

        var rows = await orders.OrderByDescending(o => o.Id).Take(query.Limit + 1)
            .Select(o => new
            {
                o.Id, o.Version, o.OrderNumber, o.BusinessDate, o.OrderType, o.Origin, o.FulfillmentType, o.CustomerName, o.TableLabel, o.TabNumber,
                o.TotalAmount, o.PaidAmount, o.IsPaid, o.ProductionStatus, o.CancellationStatus, o.CreatedAt,
                o.AcceptanceStatus, o.AcceptanceDeadline, o.FulfillmentStatus, o.ExpectedPaymentMethod, o.ChangeFor,
                // O mesmo que `Order.AwaitsDeliveryCode`, em SQL; o código em si não sai do banco.
                AwaitsDeliveryCode = o.DeliveryCode != null && o.FulfillmentType == FulfillmentType.Delivery
                    && o.AcceptanceStatus == AcceptanceStatus.Accepted && o.CancellationStatus == CancellationStatus.Active
                    && o.FulfillmentStatus != FulfillmentStatus.Delivered,
                // Unidades do primeiro nível, como no `OrderAwaitingAcceptance` (ADR-0058 item 14): um combo conta 1,
                // não 1 + partes + adicionais.
                ItemCount = o.Items.Where(i => i.Status == LineStatus.Active && i.ParentOrderItemId == null).Sum(i => (int?)i.Quantity) ?? 0,
            })
            .ToListAsync(cancellationToken);

        var page = rows.Take(query.Limit).ToList();
        var counts = await alerts.CountForOrdersAsync(page.Select(r => r.Id).ToList(), cancellationToken);
        var requireCode = page.Any(r => r.AwaitsDeliveryCode) && await codes.IsRequiredAsync(cancellationToken);
        var items = page
            .Select(r => new OrderSummaryDto(
                r.Id, r.Version, r.OrderNumber, r.BusinessDate, r.OrderType, r.Origin, r.FulfillmentType, r.CustomerName, r.TableLabel, r.TabNumber,
                r.TotalAmount, r.PaidAmount, r.TotalAmount - r.PaidAmount, r.IsPaid, r.ProductionStatus, r.CancellationStatus,
                r.AcceptanceStatus, r.AcceptanceDeadline, r.FulfillmentStatus,
                Order.IsReadyForPickupRule(r.FulfillmentType, r.ProductionStatus, r.FulfillmentStatus), r.ExpectedPaymentMethod, r.ChangeFor,
                Order.ChangeForBelowTotalRule(r.ChangeFor, r.TotalAmount), requireCode && r.AwaitsDeliveryCode, r.ItemCount,
                counts.GetValueOrDefault(r.Id), r.CreatedAt))
            .ToList();
        return new PageDto<OrderSummaryDto>(items, rows.Count > query.Limit ? Paging.EncodeCursor(items[^1].Id) : null);
    }
}

/// GET /production/orders: MARMITA e PF aceitos e ativos do expediente aberto, do mais antigo ao mais novo (RN-007.4/7.5).
/// A ordem é a do aceite: para a cozinha, o pedido do site nasce no aceite (ADR-0046 item 7); no app, aceite = criação.
internal sealed class GetProductionBoardQueryHandler(AppDbContext db, IBusinessDayReader businessDays, AlertCounter alerts, IDeliveryCodePolicy codes)
    : IQueryHandler<GetProductionBoardQuery, ProductionBoardDto>
{
    public async Task<ProductionBoardDto> HandleAsync(GetProductionBoardQuery query, CancellationToken cancellationToken)
    {
        var day = await businessDays.GetOpenAsync(cancellationToken) ?? throw new BusinessException(ErrorCodes.BusinessDayRequired);
        var orders = await db.Set<Order>().AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.BusinessDayId == day.Id && o.OrderType != OrderType.Kilo && o.CancellationStatus == CancellationStatus.Active
                && o.AcceptanceStatus == AcceptanceStatus.Accepted)
            .OrderBy(o => o.AcceptedAt ?? o.CreatedAt).ThenBy(o => o.Id)
            .ToListAsync(cancellationToken);
        var counts = await alerts.CountForOrdersAsync(orders.Select(o => o.Id).ToList(), cancellationToken);

        var requireCode = orders.Any(o => o.AwaitsDeliveryCode) && await codes.IsRequiredAsync(cancellationToken);

        var board = orders.Select(o =>
        {
            var active = o.Items.Where(i => i.Status == LineStatus.Active).ToList();
            var items = o.OrderType == OrderType.ALaCarte
                ? KitchenLines(active)
                : active.Where(i => i.ParentOrderItemId is null).OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
                    .Select(i => Line(active, i, i.Quantity))
                    .ToList();
            return (Status: o.ProductionStatus!.Value, Dto: new ProductionOrderDto(
                o.Id, o.Version, o.OrderNumber!.Value, o.OrderType, o.Origin, o.FulfillmentType, o.FulfillmentStatus, o.Label, o.Notes, o.IsPaid,
                o.CreatedAt, o.AcceptedAt ?? o.CreatedAt, requireCode && o.AwaitsDeliveryCode, items, counts.GetValueOrDefault(o.Id)));
        }).ToList();

        var groups = Enum.GetValues<ProductionStatus>().ToDictionary(
            s => UpperSnakeEnumConverter<ProductionStatus>.ToText(s),
            s => (IReadOnlyList<ProductionOrderDto>)board.Where(b => b.Status == s).Select(b => b.Dto).ToList());
        return new ProductionBoardDto(day.Id, groups);
    }

    /// À la carte (ADR-0058 itens 11 e 12, RN-311.2): lista normal com os pratos avulsos e as partes de prato dos
    /// combos que têm preparo, com os adicionais e a observação; sem a linha do combo e sem bebidas. A quantidade da
    /// parte é a de pratos a fazer (parte × combo); a do adicional, por unidade do prato, como na marmita.
    private static List<ProductionItemDto> KitchenLines(List<OrderItem> active)
    {
        IEnumerable<OrderItem> Ordered(IEnumerable<OrderItem> items) => items.OrderBy(i => i.CreatedAt).ThenBy(i => i.Id);
        var lines = new List<ProductionItemDto>();
        foreach (var top in Ordered(active.Where(i => i.ParentOrderItemId is null)))
        {
            if (top.ItemKind == OrderItemKind.FixedDish && top.RequiresPreparation)
            {
                lines.Add(Line(active, top, top.Quantity));
            }
            else if (top.ItemKind == OrderItemKind.Combo)
            {
                lines.AddRange(Ordered(active.Where(p => p.ParentOrderItemId == top.Id && p.RequiresPreparation))
                    .Select(part => Line(active, part, part.Quantity * top.Quantity)));
            }
        }

        return lines;
    }

    private static ProductionItemDto Line(List<OrderItem> active, OrderItem item, int quantity) => new(
        item.Id, item.DisplayName, item.CompositionSnapshot, quantity, item.Notes, item.RequiresPreparation,
        active.Where(a => a.ParentOrderItemId == item.Id).OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new ProductionAddonDto(a.Id, a.DisplayName, a.Quantity, a.Notes)).ToList());
}

/// GET /orders/{id}/history: a auditoria do pedido, do mais recente ao mais antigo. Inclui pagamentos e estornos,
/// que gravam o `orderId` na auditoria.
internal sealed class GetOrderHistoryQueryHandler(AppDbContext db, IEmployeeDirectory employees)
    : IQueryHandler<GetOrderHistoryQuery, PageDto<OrderHistoryEntryDto>>
{
    public async Task<PageDto<OrderHistoryEntryDto>> HandleAsync(GetOrderHistoryQuery query, CancellationToken cancellationToken)
    {
        Paging.EnsureLimit(query.Limit);
        if (!await db.Set<Order>().AnyAsync(o => o.Id == query.OrderId, cancellationToken))
        {
            throw new NotFoundException("ORDER", query.OrderId);
        }

        // audit_logs não é ITenantOwned (tenant anulável): o filtro de tenant é explícito, e a RLS é a segunda barreira.
        var tenantId = db.Tenant.TenantId;
        var logs = db.Set<AuditLog>().AsNoTracking().Where(a => a.TenantId == tenantId && a.OrderId == query.OrderId);
        if (query.Cursor is { } cursor)
        {
            var after = Paging.DecodeCursor(cursor);
            logs = logs.Where(a => a.Id.CompareTo(after) < 0);
        }

        var rows = await logs.OrderByDescending(a => a.Id).Take(query.Limit + 1).ToListAsync(cancellationToken);
        var page = rows.Take(query.Limit).ToList();
        var names = await employees.GetDisplayNamesAsync(page.Where(r => r.ActorEmployeeId is not null).Select(r => r.ActorEmployeeId!.Value), cancellationToken);

        var items = page.Select(r => new OrderHistoryEntryDto(
                r.OccurredAt, r.OperationType, r.Origin,
                r.ActorEmployeeId is { } actor ? new AuthorDto(actor, names.GetValueOrDefault(actor, string.Empty)) : null,
                Json(r.Before), Json(r.After)))
            .ToList();
        return new PageDto<OrderHistoryEntryDto>(items, rows.Count > query.Limit ? Paging.EncodeCursor(page[^1].Id) : null);
    }

    private static JsonElement? Json(string? value) => value is null ? null : JsonDocument.Parse(value).RootElement.Clone();
}
