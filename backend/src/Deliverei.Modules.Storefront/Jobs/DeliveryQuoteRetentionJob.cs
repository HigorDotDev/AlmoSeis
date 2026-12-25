using Deliverei.Infrastructure.Jobs;
using Deliverei.Infrastructure.Persistence;
using Deliverei.Modules.Storefront.Domain;
using Deliverei.Modules.Storefront.Infrastructure.Maps;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Deliverei.Modules.Storefront.Jobs;

/// Retenção da taxa por distância (ADR-0052 item 5), de hora em hora, no papel de plataforma (todos os tenants):
/// cotações 24 h depois de vencer e entradas do cache vencidas. Também libera os slugs de estabelecimento anonimizado
/// depois da quarentena (ADR-0044 item 15). Só apaga dado técnico; nada é gravado no contexto de um tenant.
internal sealed class DeliveryQuoteRetentionJob(
    IServiceScopeFactory scopes,
    IOptions<MapsOptions> options,
    TimeProvider time,
    ILogger<DeliveryQuoteRetentionJob> logger) : PeriodicJob(time, logger)
{
    public sealed record Result(int QuotesDeleted, int CacheEntriesDeleted);

    protected override bool Enabled => options.Value.RetentionJobEnabled;

    protected override TimeSpan Interval => TimeSpan.FromMinutes(options.Value.RetentionIntervalMinutes);

    protected override Task RunAsync(CancellationToken cancellationToken) => RunOnceAsync(cancellationToken);

    /// `null` quando outra réplica já está rodando. Público para os testes.
    public async Task<Result?> RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await using var transaction = await platform.Database.BeginTransactionAsync(cancellationToken);

        if (!await TryLockAsync(platform, "delivery-quote-retention", cancellationToken))
        {
            return null;
        }

        var now = Time.GetUtcNow();
        var quotesCutoff = now - DeliveryQuote.Retention;
        var quotes = await platform.Database.ExecuteSqlAsync($"DELETE FROM delivery_quotes WHERE expires_at <= {quotesCutoff}", cancellationToken);
        var cache = await platform.Database.ExecuteSqlAsync($"DELETE FROM geocode_cache_entries WHERE expires_at <= {now}", cancellationToken);
        await platform.Database.ExecuteSqlAsync($"DELETE FROM store_slugs WHERE blocked_until <= {now}", cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new Result(quotes, cache);
    }
}
