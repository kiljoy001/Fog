using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

// The membership notification turns a dead silo into one registry call. The registry is idempotent,
// so several surviving silos may observe the same death; a failed call is retried with bounded
// backoff until it succeeds or the host stops.
internal sealed class SiloFailureWatcher(ISiloHealth health, ISiloFailureSink sink) : BackgroundService
{
    private readonly Channel<string> dead = Channel.CreateUnbounded<string>();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        void OnDied(SiloAddress silo) => dead.Writer.TryWrite(silo.ToString());
        health.SiloDied += OnDied;
        try
        {
            await foreach (string silo in dead.Reader.ReadAllAsync(stoppingToken))
            {
                await RetryAsync(silo, stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            health.SiloDied -= OnDied;
        }
    }

    private async Task RetryAsync(string silo, CancellationToken stoppingToken)
    {
        TimeSpan delay = TimeSpan.FromMilliseconds(100);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await sink.FailSiloAsync(silo);
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                try
                {
                    await Task.Delay(delay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                delay = TimeSpan.FromMilliseconds(Math.Min(delay.TotalMilliseconds * 2, 5000));
            }
        }
    }
}
