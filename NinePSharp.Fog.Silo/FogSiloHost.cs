using Microsoft.Extensions.Hosting;
using Orleans.Hosting;

namespace NinePSharp.Fog.Silo;

/// <summary>A machine's silo as a host of its own, to be started and stopped with the machine.</summary>
public static class FogSiloHost
{
    /// <summary>Builds the host; <paramref name="silo"/> may add to the silo what the machine needs besides.</summary>
    public static IHost Build(FogSiloSettings settings, Action<ISiloBuilder>? silo = null) =>
        new HostBuilder()
            .UseOrleans(builder =>
            {
                builder.UseFogSilo(settings);
                silo?.Invoke(builder);
            })
            .Build();
}
