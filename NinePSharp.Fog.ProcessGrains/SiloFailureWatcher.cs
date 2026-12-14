using Microsoft.Extensions.Hosting;
using Orleans;
using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

// The membership notification turns a dead silo into one registry call. The registry is idempotent,
// so several surviving silos may observe the same death.
internal sealed class SiloFailureWatcher(ISiloHealth health, IGrainFactory grains) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        void OnDied(SiloAddress silo) => _ = FailAsync(silo);
        health.SiloDied += OnDied;
        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            health.SiloDied -= OnDied;
        }
    }

    private async Task FailAsync(SiloAddress silo)
    {
        try
        {
            await grains.GetGrain<IProcessRegistryGrain>("processes").FailSiloAsync(silo.ToString());
        }
        catch (Exception)
        {
            // A later notification or a retry of the same dead silo is harmless; the registry
            // records terminal phases, so a failure to reach it now leaves that to the next one.
        }
    }
}
