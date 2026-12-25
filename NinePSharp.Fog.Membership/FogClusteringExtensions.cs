using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Messaging;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// Clusters Orleans silos and clients on Fog's membership table: kept as files on the cluster's
/// data node (<see cref="FogMembershipFileExecutor"/>) or on a control host
/// (<see cref="FogMembershipControlExecutor"/>). The table's service and cluster are the
/// silos' own, so a silo of another cluster finds no table of its own there.
/// </summary>
public static class FogClusteringExtensions
{
    /// <summary>Makes the silo's membership table Fog's, run in the executor the factory makes.</summary>
    public static ISiloBuilder UseFogClustering(
        this ISiloBuilder builder,
        FogMembershipOptions options,
        IAdmissionList admissions,
        Func<IServiceProvider, IFogMembershipExecutor> executor)
    {
        ArgumentNullException.ThrowIfNull(builder);
        Register(builder.Services, options, admissions, executor);
        return builder;
    }

    /// <summary>Makes the client find its gateways in Fog's membership table.</summary>
    public static IClientBuilder UseFogClustering(
        this IClientBuilder builder,
        FogMembershipOptions options,
        IAdmissionList admissions,
        Func<IServiceProvider, IFogMembershipExecutor> executor)
    {
        ArgumentNullException.ThrowIfNull(builder);
        Register(builder.Services, options, admissions, executor);
        builder.Services.AddSingleton<IGatewayListProvider>(services => new FogGatewayListProvider(services.GetRequiredService<FogMembershipTable>(), options));
        return builder;
    }

    private static void Register(
        IServiceCollection services,
        FogMembershipOptions options,
        IAdmissionList admissions,
        Func<IServiceProvider, IFogMembershipExecutor> executor)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(admissions);
        ArgumentNullException.ThrowIfNull(executor);
        services.Configure<ClusterOptions>(cluster =>
        {
            cluster.ServiceId = options.ServiceId;
            cluster.ClusterId = options.ClusterId;
        });
        services.AddSingleton(services => new FogMembershipTable(executor(services), admissions, options));
        services.AddSingleton<IMembershipTable>(services => services.GetRequiredService<FogMembershipTable>());
    }
}
