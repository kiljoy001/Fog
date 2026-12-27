using Microsoft.Extensions.DependencyInjection;
using NinePSharp.Fog.Dis;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Membership;
using NinePSharp.Fog.Namespaces;
using NinePSharp.Fog.ProcessGrains;
using NinePSharp.Fog.Wasm;
using NinePSharp.Namespaces;
using NinePSharp.Namespaces.Orleans;
using Orleans;
using Orleans.Hosting;
using Orleans.Runtime;
using Orleans.Runtime.Hosting;

namespace NinePSharp.Fog.Silo;

/// <summary>
/// Makes an Orleans silo one of Fog's: it joins the cluster whose membership table is on the data
/// node, keeps its grains' state there too, and runs programs as process grains, whether their
/// images are Dis or WASM.
/// </summary>
public static class FogSiloExtensions
{
    /// <summary>Clusters the silo, gives it its storage and lets it run programs.</summary>
    public static ISiloBuilder UseFogSilo(this ISiloBuilder builder, FogSiloSettings settings)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(settings);

        // Without its helper a WASM program would run inside the silo, where a kill cannot end it.
        if (!File.Exists(settings.WasmHelper))
        {
            throw new FileNotFoundException("The silo needs the helper its WASM programs run in.", settings.WasmHelper);
        }

        builder.UseFogClustering(
            settings.Cluster,
            settings.Admissions,
            services => new FogMembershipFileExecutor(services.GetRequiredService<FogDataNode>().Table, settings.Cluster));
        builder.ConfigureEndpoints(settings.Silo.Address, settings.Silo.Port, settings.GatewayPort);
        builder.AddPlacementDirector<FogProcessPlacementStrategy, FogProcessPlacementDirector>();
        builder.AddProcessGrainLifecycle();
        builder.Services.AddSingleton(_ => new FogDataNode(settings.Machine, settings.Directory));
        builder.Services.AddGrainStorage("Default", (services, _) => new FogGrainStorage(services.GetRequiredService<FogDataNode>().Grains));
        builder.Services.AddSingleton<IResourceOperations>(services => new OrleansResourceOperations(
            new RegisteredMountableResourceResolver(
                services.GetRequiredService<IGrainFactory>(),
                [
                    ResourceProviderRegistration.For<IFogRootGrain>(FogSharedRoot.Provider),
                    ResourceProviderRegistration.For<IFogRamGrain>(FogRam.Provider),
                    .. settings.Resources,
                ])));
        builder.Services.AddSingleton<ExecLoader>(new DisLoader().LoadAsync);
        builder.Services.AddSingleton<ExecLoader>(services => new WasmLoader(
            settings.Clock,
            settings.Limits,
            settings.WasmHelper,
            services.GetRequiredService<ILocalSiloDetails>().SiloAddress.ToString()).LoadAsync);
        builder.Services.AddSingleton<IProcessHelperReaper, WasmHelperReaper>();
        return builder;
    }
}
