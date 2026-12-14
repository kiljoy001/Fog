using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NinePSharp.Fog.Kernel;
using Orleans;
using Orleans.Runtime;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Reaps the OS helper processes a silo started when that silo stops.</summary>
public sealed class ProcessHelperReapParticipant(
    ILocalSiloDetails details,
    IServiceProvider services,
    ILogger<ProcessHelperReapParticipant> logger) : ILifecycleParticipant<ISiloLifecycle>
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);

    /// <inheritdoc/>
    public void Participate(ISiloLifecycle lifecycle)
    {
        IProcessHelperReaper? reaper = services.GetService<IProcessHelperReaper>();
        if (reaper is null)
        {
            return;
        }

        lifecycle.Subscribe(
            nameof(ProcessHelperReapParticipant),
            ServiceLifecycleStage.ApplicationServices,
            _ => Task.CompletedTask,
            async cancellationToken =>
            {
                try
                {
                    await reaper.ReapAsync(details.SiloAddress.ToString(), Bound, cancellationToken);
                }
                catch (Exception error)
                {
                    logger.LogWarning(error, "reaping the silo's process helpers failed");
                }
            });
    }
}
