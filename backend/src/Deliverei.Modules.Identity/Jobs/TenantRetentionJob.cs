using Deliverei.Infrastructure.Persistence;
using Deliverei.Infrastructure.Retention;
using Deliverei.SharedKernel.Application;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Deliverei.Modules.Identity.Jobs;

/// Seção `TenantRetention`.
public sealed class TenantRetentionOptions
{
    public const string Section = "TenantRetention";

    public bool Enabled { get; set; } = true;

    public int IntervalMinutes { get; set; } = 360;
}

/// Retenção do Identity (ADR-0024 item 4), a cada 6 h:
/// - estabelecimento `CANCELED` há 90 dias tem os dados pessoais de consumidores e funcionários anonimizados, um por
///   transação, por todos os `ITenantEraser`. Não tem volta;
/// - sessões (`refresh_tokens`) vencidas há 7 dias são apagadas.
internal sealed class TenantRetentionJob(
    IServiceScopeFactory scopes,
    IOptions<TenantRetentionOptions> options,
    TimeProvider time,
    ILogger<TenantRetentionJob> logger) : BackgroundService
{
    public static readonly TimeSpan DataRetention = TimeSpan.FromDays(90);
    public static readonly TimeSpan SessionRetention = TimeSpan.FromDays(7);

    public sealed record Result(int TenantsAnonymized, int SessionsDeleted);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.IntervalMinutes), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Falha no job de retenção dos estabelecimentos cancelados.");
            }
        }
    }

    /// Público para os testes.
    public async Task<Result> RunOnceAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var anonymized = 0;
        foreach (var tenantId in await DueAsync(now, cancellationToken))
        {
            try
            {
                if (await AnonymizeAsync(tenantId, now, cancellationToken))
                {
                    anonymized++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Um estabelecimento com erro não segura os outros; a transação dele foi desfeita inteira.
                logger.LogError(ex, "Falha ao anonimizar o estabelecimento {TenantId}.", tenantId);
            }
        }

        return new Result(anonymized, await DeleteExpiredSessionsAsync(now - SessionRetention, cancellationToken));
    }

    private async Task<List<Guid>> DueAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var cutoff = now - DataRetention;
        return await platform.Database.SqlQuery<Guid>(
            $"""
            SELECT t.id AS "Value"
              FROM tenants t
              JOIN subscriptions s ON s.tenant_id = t.id
             WHERE t.anonymized_at IS NULL AND s.status = 'CANCELED' AND s.canceled_at <= {cutoff}
            """).ToListAsync(cancellationToken);
    }

    /// `false` quando outra réplica já está com ele, ou quando deixou de se enquadrar desde a lista.
    private async Task<bool> AnonymizeAsync(Guid tenantId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await using var transaction = await platform.Database.BeginTransactionAsync(cancellationToken);

        var cutoff = now - DataRetention;
        var locked = await platform.Database.SqlQuery<Guid>(
            $"""
            SELECT t.id AS "Value"
              FROM tenants t
             WHERE t.id = {tenantId} AND t.anonymized_at IS NULL
               AND EXISTS (SELECT 1 FROM subscriptions s WHERE s.tenant_id = t.id AND s.status = 'CANCELED' AND s.canceled_at <= {cutoff})
               FOR UPDATE OF t SKIP LOCKED
            """).ToListAsync(cancellationToken);
        if (locked.Count == 0)
        {
            return false;
        }

        foreach (var eraser in scope.ServiceProvider.GetServices<ITenantEraser>())
        {
            await eraser.EraseAsync(platform, tenantId, now, cancellationToken);
        }

        var auditId = scope.ServiceProvider.GetRequiredService<IIdGenerator>().New();
        await platform.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO audit_logs (id, tenant_id, origin, operation_type, entity_type, entity_id, correlation_id, occurred_at)
            VALUES ({auditId}, {tenantId}, 'SYSTEM', 'TenantAnonymized', 'TENANT', {tenantId}, 'job:tenant-retention', {now});
            UPDATE tenants SET anonymized_at = {now} WHERE id = {tenantId};
            """, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Estabelecimento {TenantId} anonimizado (cancelado há mais de 90 dias).", tenantId);
        return true;
    }

    /// Por família inteira: `replaced_by_token_id` aponta para outro token da mesma família, que pode ainda valer.
    private async Task<int> DeleteExpiredSessionsAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        return await platform.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM refresh_tokens t
             WHERE t.expires_at < {cutoff}
               AND NOT EXISTS (SELECT 1 FROM refresh_tokens f WHERE f.family_id = t.family_id AND f.expires_at >= {cutoff})
            """, cancellationToken);
    }
}
