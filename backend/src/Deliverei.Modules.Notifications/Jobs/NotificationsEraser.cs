using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Retention;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Notifications.Jobs;

/// Tokens de push dos funcionários (ADR-0024 item 4, ADR-0049).
internal sealed class NotificationsEraser : ITenantEraser
{
    public Task EraseAsync(PlatformDbContext platform, Guid tenantId, DateTimeOffset now, CancellationToken cancellationToken) =>
        platform.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM push_deliveries WHERE tenant_id = {tenantId};
            DELETE FROM push_registrations WHERE tenant_id = {tenantId};
            """, cancellationToken);
}
