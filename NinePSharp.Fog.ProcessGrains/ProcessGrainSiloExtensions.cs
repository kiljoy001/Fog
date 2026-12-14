using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Registers the silo health watcher that turns membership into process failures.</summary>
public static class ProcessGrainSiloExtensions
{
    /// <summary>Adds the process-grain lifecycle watcher to one silo.</summary>
    public static ISiloBuilder AddProcessGrainLifecycle(this ISiloBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<ISiloHealth, MembershipSiloHealth>();
            services.AddSingleton<IProcessFailureNotifier, ParentFailureNotifier>();
            services.AddSingleton<ISiloFailureSink, RegistrySiloFailureSink>();
            services.AddHostedService<SiloFailureWatcher>();
        });
        return builder;
    }
}
