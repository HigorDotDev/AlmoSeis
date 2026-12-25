using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Retention;
using Microsoft.EntityFrameworkCore;

namespace Deliverei.Modules.Identity.Jobs;

/// Funcionários, aparelhos, sessões e convites, e os textos livres da auditoria (ADR-0024 item 4). O usuário só é
/// anonimizado quando este era o último estabelecimento dele; o contato dele fica livre para outro cadastro.
internal sealed class IdentityEraser : ITenantEraser
{
    private const string EmployeeName = "Funcionário anonimizado";
    private const string DeviceName = "Aparelho";

    /// Chaves de texto livre em `before`/`after`. O resto (valores, situações, itens) é a auditoria que fica.
    private static readonly string[] FreeTextKeys = ["notes", "reason", "message", "label", "description", "justification"];

    public async Task EraseAsync(PlatformDbContext platform, Guid tenantId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await platform.Database.ExecuteSqlAsync(
            $"""
            UPDATE users u
               SET full_name = {EmployeeName},
                   email = 'anonimizado+' || u.id || '@anonimizado.invalid',
                   normalized_email = upper('anonimizado+' || u.id || '@anonimizado.invalid'),
                   email_confirmed = false,
                   phone_number = NULL,
                   phone_number_confirmed = false,
                   password_hash = '',
                   security_stamp = replace(gen_random_uuid()::text, '-', '')
             WHERE NOT u.is_platform_admin
               AND EXISTS (SELECT 1 FROM tenant_employees e WHERE e.user_id = u.id AND e.tenant_id = {tenantId})
               AND NOT EXISTS (SELECT 1 FROM tenant_employees e JOIN tenants t ON t.id = e.tenant_id
                                WHERE e.user_id = u.id AND e.tenant_id <> {tenantId} AND t.anonymized_at IS NULL)
            """, cancellationToken);

        await platform.Database.ExecuteSqlAsync(
            $"""
            UPDATE tenant_employees
               SET display_name = {EmployeeName}, pin_hash = NULL, security_stamp = gen_random_uuid(),
                   status = 'INACTIVE', deactivated_at = coalesce(deactivated_at, {now})
             WHERE tenant_id = {tenantId};
            UPDATE shared_devices SET name = {DeviceName}, revoked_at = coalesce(revoked_at, {now}) WHERE tenant_id = {tenantId};
            UPDATE employee_invitations SET status = 'REVOKED' WHERE tenant_id = {tenantId} AND status = 'PENDING';
            DELETE FROM refresh_tokens WHERE tenant_id = {tenantId};
            UPDATE audit_logs
               SET before = CASE WHEN entity_type NOT IN ('CUSTOMER', 'SHARED_DEVICE') THEN before - {FreeTextKeys} END,
                   after = CASE WHEN entity_type NOT IN ('CUSTOMER', 'SHARED_DEVICE') THEN after - {FreeTextKeys} END
             WHERE tenant_id = {tenantId} AND (before IS NOT NULL OR after IS NOT NULL);
            """, cancellationToken);
    }
}
