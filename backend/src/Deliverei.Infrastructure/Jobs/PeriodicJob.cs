using Deliverei.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Deliverei.Infrastructure.Jobs;

/// Laço dos jobs de plataforma (07 §7.11): espera o intervalo, roda e, se falhar, registra e tenta no próximo.
public abstract class PeriodicJob(TimeProvider time, ILogger logger) : BackgroundService
{
    protected TimeProvider Time { get; } = time;

    protected ILogger Logger { get; } = logger;

    protected virtual bool Enabled => true;

    /// Também roda ao subir, sem esperar o primeiro intervalo.
    protected virtual bool RunsAtStart => false;

    /// Lido só com o job ligado.
    protected abstract TimeSpan Interval { get; }

    protected abstract Task RunAsync(CancellationToken cancellationToken);

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval, Time);
        if (!RunsAtStart && !await timer.WaitForNextTickAsync(stoppingToken))
        {
            return;
        }

        do
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.LogError(ex, "Falha no job {Job}.", GetType().Name);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// Uma réplica por vez, até o fim da transação aberta em `platform`. `false`: outra já está rodando.
    protected static async Task<bool> TryLockAsync(PlatformDbContext platform, string name, CancellationToken cancellationToken) =>
        (await platform.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({"job:" + name}, 0)) AS \"Value\"")
            .ToListAsync(cancellationToken)).Single();
}
