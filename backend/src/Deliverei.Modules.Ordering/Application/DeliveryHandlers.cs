using Deliverei.Infrastructure.Audit;
using Deliverei.Infrastructure.Concurrency;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Closing.Contracts;
using Deliverei.Modules.Identity.Contracts;
using Deliverei.Modules.Ordering.Contracts;
using Deliverei.Modules.Ordering.Domain;
using Deliverei.Modules.Storefront.Contracts;
using Deliverei.SharedKernel.Application;
using Deliverei.SharedKernel.Domain;
using Deliverei.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Ordering.Application;

/// GET /deliveries (ADR-0067): o entregador não tem `orders.view`; vê só as entregas em aberto do expediente.
internal sealed class ListDeliveriesQueryHandler(AppDbContext db, IBusinessDayReader businessDays, IDeliveryCodePolicy codes)
    : IQueryHandler<ListDeliveriesQuery, ItemsDto<DeliveryDto>>
{
    public async Task<ItemsDto<DeliveryDto>> HandleAsync(ListDeliveriesQuery query, CancellationToken cancellationToken)
    {
        if (await businessDays.GetOpenAsync(cancellationToken) is not { } day)
        {
            return new ItemsDto<DeliveryDto>([]);
        }

        var orders = await db.Set<Order>().AsNoTracking()
            .Include(o => o.Items)
            .Where(o => o.BusinessDayId == day.Id && o.FulfillmentType == FulfillmentType.Delivery
                && o.AcceptanceStatus == AcceptanceStatus.Accepted && o.CancellationStatus == CancellationStatus.Active
                && (o.FulfillmentStatus == FulfillmentStatus.OutForDelivery
                    || ((o.FulfillmentStatus == FulfillmentStatus.Pending || o.FulfillmentStatus == null)
                        && o.ProductionStatus == ProductionStatus.Completed)))
            .ToListAsync(cancellationToken);

        var requireCode = orders.Any(o => o.AwaitsDeliveryCode) && await codes.IsRequiredAsync(cancellationToken);
        return new ItemsDto<DeliveryDto>(orders
            .OrderBy(o => o.FulfillmentStatus == FulfillmentStatus.OutForDelivery ? 0 : 1)
            .ThenBy(o => o.OutForDeliveryAt ?? o.ProductionStatusChangedAt).ThenBy(o => o.Id)
            .Select(o => new DeliveryDto(
                o.Id, o.Version, o.OrderNumber!.Value, o.FulfillmentStatus ?? FulfillmentStatus.Pending, o.OutForDeliveryAt,
                o.CustomerName ?? string.Empty, o.CustomerPhone, o.DeliveryAddress!, o.Notes,
                o.Items.Where(i => i.Status == LineStatus.Active && i.ParentOrderItemId is null)
                    .OrderBy(i => i.CreatedAt).ThenBy(i => i.Id)
                    .Select(i => new DeliveryItemDto(i.Quantity, i.DisplayName)).ToList(),
                o.TotalAmount, o.Balance, o.ExpectedPaymentMethod, o.ChangeFor, requireCode && o.AwaitsDeliveryCode))
            .ToList());
    }
}

/// POST /deliveries/{orderId}/complete (ADR-0067): só `OUT_FOR_DELIVERY` → `DELIVERED`. Pedido que não é entrega → 404,
/// como se não existisse. O pagamento não muda: o caixa registra quando o dinheiro chega.
internal sealed class CompleteDeliveryHandler(
    AppDbContext db,
    IConcurrencyContext concurrency,
    IBusinessDayReader businessDays,
    DeliveryCodeGate codes,
    IAuditWriter audit,
    TimeProvider time) : ICommandHandler<CompleteDeliveryCommand, AuthOutcome<DeliveryCompletedDto>>
{
    public async Task<AuthOutcome<DeliveryCompletedDto>> HandleAsync(CompleteDeliveryCommand command, CancellationToken cancellationToken)
    {
        if (!await db.Set<Order>().AnyAsync(o => o.Id == command.OrderId && o.FulfillmentType == FulfillmentType.Delivery, cancellationToken))
        {
            throw new NotFoundException("ORDER", command.OrderId);
        }

        await codes.LockAsync(command.OrderId, cancellationToken);
        var order = await OrderRules.LoadForEditAsync(db, businessDays, concurrency, command.OrderId, cancellationToken);
        if (order.FulfillmentStatus != FulfillmentStatus.OutForDelivery)
        {
            throw BusinessException.Validation("fulfillmentStatus", "Este pedido ainda não saiu para entrega ou já foi entregue.");
        }

        if (await codes.CheckAsync(order, command.Request.DeliveryCode, skipReason: null, cancellationToken) is { } refused)
        {
            return refused.As<DeliveryCompletedDto>();
        }

        order.ChangeFulfillment(FulfillmentStatus.Delivered, time.GetUtcNow());
        audit.Add("OrderFulfillmentChanged", order.SyncEntityType, order.Id, order.Id,
            before: new { fulfillmentStatus = "OUT_FOR_DELIVERY" }, after: new { fulfillmentStatus = "DELIVERED" });
        return AuthOutcome<DeliveryCompletedDto>.Success(new DeliveryCompletedDto(order.Id));
    }
}
