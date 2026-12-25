using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Retention;
using Deliverei.Modules.Ordering.Domain;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Ordering.Jobs;

/// Consumidores (cadastro e o que os pedidos guardam deles) e os textos livres dos pedidos (ADR-0024 item 4).
internal sealed class OrderingEraser : ITenantEraser
{
    private const string RemovedText = "Texto removido";

    public async Task EraseAsync(PlatformDbContext platform, Guid tenantId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await platform.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM customer_addresses WHERE tenant_id = {tenantId};
            UPDATE customers
               SET name = {Customer.AnonymizedName}, phone_number = NULL, notes = NULL, anonymized_at = coalesce(anonymized_at, {now})
             WHERE tenant_id = {tenantId};
            UPDATE orders
               SET customer_name = CASE WHEN customer_name IS NOT NULL THEN {Order.AnonymizedCustomerName} END,
                   customer_phone = NULL,
                   delivery_address = CASE WHEN delivery_address IS NOT NULL THEN jsonb_build_object('street', {Order.AnonymizedAddressStreet}::text) END,
                   notes = NULL,
                   cancellation_reason = CASE WHEN cancellation_reason IS NOT NULL THEN {RemovedText} END,
                   rejection_message = CASE WHEN rejection_message IS NOT NULL THEN {RemovedText} END
             WHERE tenant_id = {tenantId};
            UPDATE order_items SET notes = NULL WHERE tenant_id = {tenantId} AND notes IS NOT NULL;
            UPDATE order_change_events SET details = jsonb_build_object()
             WHERE tenant_id = {tenantId}
               AND change_kind IN ('ITEM_NOTES_CHANGED', 'ORDER_NOTES_CHANGED', 'FULFILLMENT_CHANGED', 'ORDER_CANCELED');
            DELETE FROM order_tracking_tokens WHERE tenant_id = {tenantId};
            DELETE FROM web_order_intakes WHERE tenant_id = {tenantId};
            """, cancellationToken);
    }
}
