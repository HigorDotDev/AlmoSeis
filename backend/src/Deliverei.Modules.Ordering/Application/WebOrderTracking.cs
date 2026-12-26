using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Security;
using Deliverei.Infrastructure.Tenancy;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.Modules.Ordering.Domain;
using Deliverei.Modules.Storefront.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Ordering.Application;

/// Token → tenant para o middleware das rotas públicas (ADR-0045 item 4), antes de o tenant existir na sessão. Só pela
/// função `resolve_tracking_token` (05 §5.17 0007): a tabela não tem leitura aberta, e a função devolve só o tenant e o
/// prazo do hash pedido.
internal sealed class TrackingTokenResolver(AppDbContext db, ISecretHasher hasher) : ITrackingTokenResolver
{
    public async Task<TrackingTokenResolution?> ResolveAsync(string trackingToken, CancellationToken cancellationToken)
    {
        if (!TrackingTokens.LooksValid(trackingToken))
        {
            return null;
        }

        var hash = hasher.Hash(trackingToken);
        var rows = await db.Database
            .SqlQuery<TokenRow>($"SELECT tenant_id, expires_at FROM resolve_tracking_token({hash}::bpchar)")
            .ToListAsync(cancellationToken);
        return rows is [var row] ? new TrackingTokenResolution(row.TenantId, row.ExpiresAt) : null;
    }

    private sealed record TokenRow(Guid TenantId, DateTimeOffset ExpiresAt);
}

/// Pedido do token, no tenant já resolvido (query filter e RLS valem). Token inexistente → `404 NotFound` sem dizer
/// mais nada; vencido → `410 TrackingExpired` (ADR-0047 item 4).
internal sealed class TrackedOrderLoader(AppDbContext db, ISecretHasher hasher, TimeProvider time)
{
    public async Task<(Guid OrderId, DateTimeOffset ExpiresAt)> FindAsync(string trackingToken, CancellationToken cancellationToken)
    {
        if (!TrackingTokens.LooksValid(trackingToken))
        {
            throw new NotFoundException("ORDER");
        }

        var hash = hasher.Hash(trackingToken);
        var row = await db.Set<OrderTrackingToken>().AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken)
            ?? throw new NotFoundException("ORDER");
        if (row.ExpiresAt <= time.GetUtcNow())
        {
            throw new BusinessException(ErrorCodes.TrackingExpired);
        }

        return (row.OrderId, row.ExpiresAt);
    }
}

/// GET /public/tracking/{token} (ADR-0047).
internal sealed class GetWebOrderTrackingQueryHandler(
    AppDbContext db,
    TrackedOrderLoader tokens,
    IStorefrontGate storefront,
    TimeProvider time) : IQueryHandler<GetWebOrderTrackingQuery, WebOrderTrackingDto>, IPublicHandler
{
    public async Task<WebOrderTrackingDto> HandleAsync(GetWebOrderTrackingQuery query, CancellationToken cancellationToken)
    {
        var (orderId, expiresAt) = await tokens.FindAsync(query.TrackingToken, cancellationToken);
        var order = await db.Set<Order>()
            .AsNoTracking()
            .Include(o => o.Items).ThenInclude(i => i.Components)
            .AsSplitQuery()
            .SingleAsync(o => o.Id == orderId, cancellationToken);
        return await WebOrderTracking.BuildAsync(db, storefront, order, expiresAt, time.GetUtcNow(), cancellationToken);
    }
}

/// POST /public/tracking/{token}/withdraw (ADR-0046 item 17): desistência enquanto aguarda aceite.
internal sealed class WithdrawWebOrderByTrackingHandler(
    AppDbContext db,
    TrackedOrderLoader tokens,
    WebOrderWithdrawal withdrawal,
    IStorefrontGate storefront,
    TimeProvider time) : ICommandHandler<WithdrawWebOrderByTrackingCommand, WebOrderTrackingDto>, IPublicHandler
{
    public async Task<WebOrderTrackingDto> HandleAsync(WithdrawWebOrderByTrackingCommand command, CancellationToken cancellationToken)
    {
        var (orderId, expiresAt) = await tokens.FindAsync(command.TrackingToken, cancellationToken);
        var order = await withdrawal.WithdrawAsync(orderId, cancellationToken);
        return await WebOrderTracking.BuildAsync(db, storefront, order, expiresAt, time.GetUtcNow(), cancellationToken);
    }
}

/// O que o ADR-0047 (itens 5 a 7) manda mostrar, e nada além.
internal static class WebOrderTracking
{
    public static async Task<WebOrderTrackingDto> BuildAsync(
        AppDbContext db, IStorefrontGate storefront, Order order, DateTimeOffset expiresAt, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var store = await storefront.GetAsync(cancellationToken);
        var changedByStore = await db.Set<OrderChangeEvent>().AnyAsync(e => e.OrderId == order.Id, cancellationToken);
        var status = Status(order, now);

        // Árvore do pedido (ADR-0058 item 9): no `COMBO`, as partes (com os adicionais de cada prato); nos demais, os
        // adicionais. Nome de exibição do snapshot, como no app ("Açaí 500 ml", "Refrigerante Lata 350 ml · Coca-Cola").
        var active = order.Items.Where(i => i.Status == LineStatus.Active).ToList();
        List<OrderItem> Children(OrderItem parent) =>
            active.Where(a => a.ParentOrderItemId == parent.Id).OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).ToList();
        List<TrackingAddonDto> Addons(OrderItem parent) =>
            Children(parent).Select(a => new TrackingAddonDto(a.DisplayName, a.Quantity, a.UnitPrice, a.LineTotal)).ToList();
        TrackingItemDto Line(OrderItem i, IReadOnlyList<TrackingAddonDto> addons, IReadOnlyList<TrackingItemDto> parts) => new(
            i.ItemKind, i.DisplayName, i.CompositionSnapshot, i.Quantity, i.UnitPrice, i.LineTotal, i.Notes, addons, parts);

        var items = active.Where(i => i.ParentOrderItemId is null)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
            .Select(i => i.ItemKind == OrderItemKind.Combo
                ? Line(i, [], Children(i).Select(part => Line(part, Addons(part), [])).ToList())
                : Line(i, Addons(i), []))
            .ToList();

        var rejection = order.RejectionReasonCode is { } reason
            ? new TrackingRejectionDto(reason, reason == RejectionReason.SuspectedPrank ? null : order.RejectionMessage)
            : null;
        var address = store.Address is { } a ? new TrackingStoreAddressDto(a.Street, a.Number, a.Complement, a.Neighborhood, a.City, a.State) : null;

        var etag = $"\"{order.Version}-{UpperSnakeEnumConverter<TrackingStatus>.ToText(status)}-{store.SettingsVersion}-{store.Slug}\"";
        return new WebOrderTrackingDto(
            order.Version,
            new TrackingStoreDto(store.Slug, store.PublicName, store.ContactPhone, address, store.TimeZone),
            order.OrderNumber,
            order.CreatedAt,
            status,
            order.AcceptanceStatus,
            order.AcceptanceDeadline,
            order.EstimatedReadyMinutes,
            status == TrackingStatus.AwaitingAcceptance,
            Timeline(order),
            rejection,
            order.FulfillmentType,
            FirstName(order.CustomerName),
            order.FulfillmentType == FulfillmentType.Delivery && order.DeliveryAddress is { } d ? new TrackingAddressDto(d.Street, d.Number) : null,
            items,
            order.ItemsTotal,
            order.DeliveryFee,
            order.DeliveryDistanceKm,
            order.TotalAmount,
            order.ExpectedPaymentMethod,
            order.ChangeFor,
            changedByStore,
            store.RequiresDeliveryCode && order.AwaitsDeliveryCode ? order.DeliveryCode : null,
            expiresAt)
        {
            ETag = etag,
        };
    }

    /// Tabela do ADR-0047 item 7.
    public static TrackingStatus Status(Order order, DateTimeOffset now)
    {
        if (order.CancellationStatus == CancellationStatus.Canceled)
        {
            return TrackingStatus.Canceled;
        }

        return order.AcceptanceStatus switch
        {
            AcceptanceStatus.AwaitingPayment => TrackingStatus.AwaitingPayment,
            AcceptanceStatus.AwaitingAcceptance => order.HasAcceptanceExpired(now) ? TrackingStatus.Expired : TrackingStatus.AwaitingAcceptance,
            AcceptanceStatus.Rejected => TrackingStatus.Rejected,
            AcceptanceStatus.Expired => TrackingStatus.Expired,
            AcceptanceStatus.Withdrawn => TrackingStatus.Withdrawn,
            _ => (order.FulfillmentStatus, order.ProductionStatus) switch
            {
                (FulfillmentStatus.Delivered, _) => TrackingStatus.Delivered,
                (FulfillmentStatus.PickedUp, _) => TrackingStatus.PickedUp,
                (FulfillmentStatus.OutForDelivery, _) => TrackingStatus.OutForDelivery,
                (_, ProductionStatus.Completed) => order.FulfillmentType == FulfillmentType.Delivery
                    ? TrackingStatus.ReadyForDelivery
                    : TrackingStatus.ReadyForPickup,
                (_, ProductionStatus.InProgress) => TrackingStatus.InPreparation,
                _ => TrackingStatus.Confirmed,
            },
        };
    }

    private static List<TrackingStepDto> Timeline(Order o)
    {
        var steps = new List<TrackingStepDto> { new(TrackingStep.Submitted, o.CreatedAt) };
        void Add(TrackingStep step, DateTimeOffset? at)
        {
            if (at is { } value)
            {
                steps.Add(new TrackingStepDto(step, value));
            }
        }

        Add(TrackingStep.Accepted, o.IsAccepted ? o.AcceptedAt : null);
        Add(TrackingStep.InPreparation, o.ProductionStatus == ProductionStatus.InProgress ? o.ProductionStatusChangedAt : null);
        Add(TrackingStep.Ready, o.ProductionStatus == ProductionStatus.Completed ? o.ProductionStatusChangedAt : null);
        Add(TrackingStep.OutForDelivery, o.OutForDeliveryAt);
        Add(TrackingStep.Delivered, o.DeliveredAt);
        Add(TrackingStep.PickedUp, o.PickedUpAt);
        Add(TrackingStep.Rejected, o.RejectedAt);
        Add(TrackingStep.Expired, o.ExpiredAt);
        Add(TrackingStep.Withdrawn, o.WithdrawnAt);
        Add(TrackingStep.Canceled, o.CanceledAt);
        return steps.OrderBy(s => s.At).ToList();
    }

    /// Só o primeiro nome ("Pedido de Carla", ADR-0047 item 5).
    private static string FirstName(string? name) =>
        string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries)[0];
}
