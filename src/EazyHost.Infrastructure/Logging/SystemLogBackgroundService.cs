using EazyHost.Core.Entities;
using EazyHost.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EazyHost.Infrastructure.Logging;

public class SystemLogBackgroundService : BackgroundService
{
    private readonly SystemLogChannel _channel;
    private readonly IServiceScopeFactory _scopeFactory;
    private DateTime _lastPruneUtc = DateTime.MinValue;
    private const int RetentionDays = 30;

    public SystemLogBackgroundService(SystemLogChannel channel, IServiceScopeFactory scopeFactory)
    {
        _channel = channel;
        _scopeFactory = scopeFactory;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<SystemLog>(64);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await _channel.Reader.WaitToReadAsync(stoppingToken))
                    break;

                batch.Clear();
                while (batch.Count < 50 && _channel.Reader.TryRead(out var item))
                    batch.Add(item);

                if (batch.Count > 0)
                    await PersistBatchAsync(batch, stoppingToken);

                if (DateTime.UtcNow - _lastPruneUtc > TimeSpan.FromHours(6))
                {
                    await PruneOldLogsAsync(stoppingToken);
                    _lastPruneUtc = DateTime.UtcNow;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Never crash host if DB is temporarily unavailable during startup/migration
                try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); } catch { break; }
            }
        }
    }

    private async Task PersistBatchAsync(List<SystemLog> batch, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EazyHostDbContext>();
        db.SystemLogs.AddRange(batch);
        await db.SaveChangesAsync(ct);
    }

    private async Task PruneOldLogsAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EazyHostDbContext>();
        var cutoff = DateTime.UtcNow.AddDays(-RetentionDays);
        await db.SystemLogs.Where(l => l.CreatedAtUtc < cutoff).ExecuteDeleteAsync(ct);
    }
}
