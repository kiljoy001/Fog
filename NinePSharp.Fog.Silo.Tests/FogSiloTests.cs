using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.ProcessGrains;
using NinePSharp.Fog.Silo.Tests.Support;
using NinePSharp.Fog.Wasm;
using NinePSharp.Namespaces;
using NinePSharp.Namespaces.Orleans;
using Xunit;

namespace NinePSharp.Fog.Silo.Tests;

/// <summary>
/// The silo host as a machine runs it: Dis and WASM programs are process grains alike on any silo
/// of the cluster, and what the grains know is on the data node, so it outlives the silos.
/// </summary>
public sealed class FogSiloTests
{
    [Fact]
    public async Task DisAndWasmProgramsRunAlikeAsProcessGrainsAcrossTheCluster()
    {
        await using var machines = new FogMachines(2);
        await machines.StartAsync(0);
        await machines.StartAsync(1);
        await machines.ConnectAsync();
        long parent = await machines.SpawnAsync(0, 0);

        foreach ((string image, string[] argv, string output, string status) in new[]
        {
            ("echo.dis", new[] { "echo", "hello" }, "hello\n", string.Empty),
            ("hello.wasm", ["hello"], "hello", string.Empty),
            ("status.dis", ["status", "fail"], string.Empty, "usage"),
            ("exit-3.wasm", ["report"], string.Empty, "wasm-exit 3"),
        })
        {
            long child = await machines.SpawnAsync(parent, 1);
            Assert.Equal((await machines.AddressAsync(1)).ToString(), await machines.Process(child).GetHostAsync());
            await machines.RunAsync(child, image, argv);
            FogWaitmsgModel ended = await machines.WaitAsync(parent);
            Assert.Equal(child, ended.Pid);
            Assert.Equal(status.Length == 0 ? string.Empty : $"{argv[0]} {child}: {status}", ended.Message);
            Assert.Equal(output, await machines.Process(child).ReadStdoutAsync());
        }

        Assert.Empty(machines.Fatal);
    }

    [Fact]
    public async Task AProcessWhoseMachineIsLostFailsAndItsParentIsTold()
    {
        await using var machines = new FogMachines(2);
        await machines.StartAsync(0);
        IHost lost = await machines.StartAsync(1);
        await machines.ConnectAsync();
        long parent = await machines.SpawnAsync(0, 0);
        long child = await machines.SpawnAsync(parent, 1);
        await machines.RunAsync(child, "spin.dis", "spin");

        await machines.LoseAsync(lost);
        FogWaitmsgModel ended = await machines.WaitAsync(parent);
        Assert.Equal(child, ended.Pid);
        Assert.EndsWith(FogProcessGrain.SiloLostStatus, ended.Message, StringComparison.Ordinal);

        // The first silo reads from the data node what the lost one had saved.
        FogProcessState state = await machines.Process(child).GetStateAsync();
        Assert.Equal((ProcessPhase.Failed, parent, "spin"), (state.Phase, state.ParentPid, state.Text));
    }

    [Fact]
    public async Task ProcessesAreRememberedByTheDataNodeWhenEverySiloHasStopped()
    {
        await using var machines = new FogMachines(2);
        IHost first = await machines.StartAsync(0);
        await machines.ConnectAsync();
        long parent = await machines.SpawnAsync(0, 0);
        long child = await machines.SpawnAsync(parent, 0);
        await machines.RunAsync(child, "status.dis", "status", "fail");
        FogWaitmsgModel ended = await machines.WaitAsync(parent);
        await first.StopAsync().WaitAsync(FogMachines.Bound);

        await machines.StartAsync(1);
        await machines.ConnectAsync();
        FogProcessState state = await machines.Process(child).GetStateAsync();
        Assert.Equal(ProcessPhase.Exited, state.Phase);
        Assert.Contains("usage", ended.Message, StringComparison.Ordinal);
        Assert.True(await machines.SpawnAsync(0, 1) > child, "a pid is not given out twice");
    }

    [Fact]
    public async Task ASiloWithoutTheHelperOfItsWasmProgramsIsRefused()
    {
        await using var machines = new FogMachines(1);
        FogSiloSettings settings = await machines.SettingsAsync(0) with { WasmHelper = "/nowhere/fog-wasm-helper.dll" };
        FileNotFoundException error = Assert.Throws<FileNotFoundException>(() => FogSiloHost.Build(settings));
        Assert.Equal("/nowhere/fog-wasm-helper.dll", error.FileName);
        Assert.StartsWith("The silo needs the helper its WASM programs run in.", error.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>("settings", () => FogSiloHost.Build(null!));
        Assert.Throws<ArgumentNullException>("builder", () => FogSiloExtensions.UseFogSilo(null!, settings));
    }

    [Fact]
    public async Task AWasmProgramIsHeldToTheOperatorsLimitsAndASiloMayServeResourcesOfItsOwn()
    {
        await using var machines = new FogMachines(1);
        IHost host = await machines.StartAsync(0, settings => settings with
        {
            Limits = new WasmLimits(HostCalls: 0),
            Resources = [ResourceProviderRegistration.For<IFogRamGrain>("scratch")],
        });
        await machines.ConnectAsync();
        long pid = await machines.SpawnAsync(0, 0);
        await machines.RunAsync(pid, "hello.wasm", "hello");
        await FogMachines.UntilAsync(() => machines.Process(pid).IsRunCompleteAsync());
        Assert.Equal(string.Empty, await machines.Process(pid).ReadStdoutAsync());
        Assert.False(string.IsNullOrEmpty((await machines.Process(pid).GetStateAsync()).TerminalStatus));

        IResourceOperations operations = host.Services.GetRequiredService<IResourceOperations>();
        var scratch = new ResourceHandle(new ResourceIdentity("scratch", "s", 0), QidType.QTDIR);
        Assert.Null(await operations.WalkAsync(scratch, "absent", default));
        var unknown = new ResourceHandle(new ResourceIdentity("unknown", "s", 0), QidType.QTDIR);
        await Assert.ThrowsAnyAsync<Exception>(async () => await operations.WalkAsync(unknown, "absent", default));
    }

    [Fact]
    public async Task AStoppedSiloLetsGoOfTheDataNodeAndLeavesTheMachineItsMount()
    {
        await using var machines = new FogMachines(1);
        FogSiloSettings settings = await machines.SettingsAsync(0);
        IHost host = FogSiloHost.Build(settings, silo => silo.Services.AddSingleton(this));
        Assert.Same(this, host.Services.GetRequiredService<FogSiloTests>());
        Assert.IsType<WasmHelperReaper>(host.Services.GetRequiredService<IProcessHelperReaper>());
        FogDataNode node = host.Services.GetRequiredService<FogDataNode>();
        await node.Table.WriteAsync("t", [1], default);
        await node.Grains.WriteAsync("g", [2], default);
        await settings.Machine.StatAsync("/n/cluster/t");
        await settings.Machine.StatAsync("/n/cluster/grains/g");

        host.Dispose();
        await Assert.ThrowsAnyAsync<Exception>(() => node.Table.ReadAsync("t", default));
        await Assert.ThrowsAnyAsync<Exception>(() => node.Grains.ReadAsync("g", default));
        await settings.Machine.StatAsync("/n/cluster/t");
    }
}
