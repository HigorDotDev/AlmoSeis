using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Retention;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Storefront.Jobs;

/// A página sai do ar com o telefone e o endereço (muitas vezes a casa do dono), e os slugs ficam bloqueados por 12 meses
/// (ADR-0044 item 15); depois disso o `DeliveryQuoteRetentionJob` os libera.
internal sealed class StorefrontEraser : ITenantEraser
{
    private const int SlugQuarantineMonths = 12;

    public Task EraseAsync(PlatformDbContext platform, Guid tenantId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var blockedUntil = now.AddMonths(SlugQuarantineMonths);
        return platform.Database.ExecuteSqlAsync(
            $"""
            UPDATE storefront_settings
               SET is_page_active = false, contact_phone = NULL,
                   address_street = NULL, address_number = NULL, address_complement = NULL, address_neighborhood = NULL,
                   address_zip_code = NULL, latitude = NULL, longitude = NULL, location_confirmed_at = NULL
             WHERE tenant_id = {tenantId};
            UPDATE store_slugs SET blocked_until = {blockedUntil} WHERE tenant_id = {tenantId};
            DELETE FROM delivery_quotes WHERE tenant_id = {tenantId};
            DELETE FROM geocode_cache_entries WHERE tenant_id = {tenantId};
            """, cancellationToken);
    }
}
