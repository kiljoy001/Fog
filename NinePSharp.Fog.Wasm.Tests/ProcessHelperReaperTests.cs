using NinePSharp.Fog.Wasm;
using Xunit;
using OsProcess = System.Diagnostics.Process;

namespace NinePSharp.Fog.Wasm.Tests;

/// <summary>The per-silo WASM helper registry and its bounded reaper.</summary>
[Collection("wasm-helpers")]
public sealed class ProcessHelperReaperTests
{
    [Fact]
    public async Task KillingOneOwnerLeavesTheOtherOwnersHelperAlive()
    {
        using OsProcess first = StartSleep();
        using OsProcess second = StartSleep();
        string one = "owner-one-" + Guid.NewGuid().ToString("N");
        string two = "owner-two-" + Guid.NewGuid().ToString("N");
        WasmHelper.AddRunning(one, first);
        WasmHelper.AddRunning(two, second);
        try
        {
            await WasmHelper.KillSiloAsync(one, TimeSpan.FromSeconds(5));

            Assert.True(first.HasExited);
            Assert.False(second.HasExited);
            Assert.Empty(WasmHelper.RunningIdsOf(one));
            Assert.Contains(second.Id, WasmHelper.RunningIdsOf(two));
        }
        finally
        {
            await WasmHelper.KillAllAsync();
        }
    }

    [Fact]
    public async Task AWaitOnACancelledTokenThrows()
    {
        using OsProcess helper = StartSleep();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => WasmHelper.WaitForExitAsync(helper, cancellation.Token));
    }

    [Fact]
    public async Task KillingAnOwnerWithNoHelpersReturns()
    {
        await WasmHelper.KillSiloAsync("missing-owner-" + Guid.NewGuid().ToString("N"), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task RemovingOneHelperKeepsTheOtherUntilTheLastOne()
    {
        using OsProcess first = StartSleep();
        using OsProcess second = StartSleep();
        string owner = "owner-remove-" + Guid.NewGuid().ToString("N");
        WasmHelper.AddRunning(owner, first);
        WasmHelper.AddRunning(owner, second);
        try
        {
            WasmHelper.RemoveRunning(owner, first.Id);

            Assert.DoesNotContain(first.Id, WasmHelper.RunningIdsOf(owner));
            Assert.Contains(second.Id, WasmHelper.RunningIdsOf(owner));

            WasmHelper.RemoveRunning(owner, second.Id);
            Assert.Empty(WasmHelper.RunningIdsOf(owner));
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            if (!first.HasExited)
            {
                first.Kill();
            }
        }
    }

    [Fact]
    public async Task KillingEveryOwnerKillsEveryHelper()
    {
        using OsProcess first = StartSleep();
        using OsProcess second = StartSleep();
        WasmHelper.AddRunning("owner-all-one-" + Guid.NewGuid().ToString("N"), first);
        WasmHelper.AddRunning("owner-all-two-" + Guid.NewGuid().ToString("N"), second);

        await WasmHelper.KillAllAsync();

        Assert.True(first.HasExited);
        Assert.True(second.HasExited);
        Assert.Empty(WasmHelper.RunningIds);
    }

    [Fact]
    public async Task KillingAnOwnerKillsTheHelpersProcessTree()
    {
        using OsProcess parent = OsProcess.Start(new System.Diagnostics.ProcessStartInfo("bash", "-c \"sleep 30 & echo $!; wait\"")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("bash did not start");
        string? line = await parent.StandardOutput.ReadLineAsync();
        int child = int.Parse(line ?? throw new InvalidOperationException("no child pid"), System.Globalization.CultureInfo.InvariantCulture);
        string owner = "owner-tree-" + Guid.NewGuid().ToString("N");
        WasmHelper.AddRunning(owner, parent);
        try
        {
            await WasmHelper.KillSiloAsync(owner, TimeSpan.FromSeconds(5));

            Assert.True(parent.HasExited);
            await WaitForGoneAsync(child);
        }
        finally
        {
            await WasmHelper.KillAllAsync();
            if (!parent.HasExited)
            {
                parent.Kill(entireProcessTree: true);
            }

            if (Directory.Exists($"/proc/{child}"))
            {
                try
                {
                    OsProcess.GetProcessById(child).Kill(entireProcessTree: true);
                }
                catch (ArgumentException)
                {
                }
            }
        }
    }

    [Fact]
    public async Task ACancelledHelperDoesNotStart()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => WasmHelper.RunAsync(null!, Array.Empty<byte>(), Array.Empty<string>(), "unused", "owner", cancellationToken: cancellation.Token));
    }

    private static OsProcess StartSleep()
        => OsProcess.Start(new System.Diagnostics.ProcessStartInfo("sleep", "30")
        {
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("sleep did not start");

    private static async Task WaitForGoneAsync(int pid)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (!Directory.Exists($"/proc/{pid}"))
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"helper child {pid} was not reaped");
    }
}
