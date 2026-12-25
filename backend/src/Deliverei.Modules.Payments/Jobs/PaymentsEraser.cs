using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Retention;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Payments.Jobs;

/// O rótulo do pagamento costuma ser o nome de quem pagou na divisão da conta (ADR-0024 item 4). O motivo do estorno fica:
/// é a justificativa do registro financeiro.
internal sealed class PaymentsEraser : ITenantEraser
{
    public Task EraseAsync(PlatformDbContext platform, Guid tenantId, DateTimeOffset now, CancellationToken cancellationToken) =>
        platform.Database.ExecuteSqlAsync(
            $"UPDATE payments SET label = NULL WHERE tenant_id = {tenantId} AND label IS NOT NULL", cancellationToken);
}
