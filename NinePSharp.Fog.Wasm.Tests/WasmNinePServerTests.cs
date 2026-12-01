using System.Net.Sockets;
using System.Runtime.InteropServices;
using NinePSharp.Client;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using NinePSharp.Messages;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class WasmNinePServerTests
{
    [Fact]
    public async Task ARequestAfterReapIsFenced()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);
        await init.CloseAsync(fd);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint file = client.GetNextFid();
        await client.WalkAsync(root, file, ["tmp", "f"]);
        await client.OpenAsync(file, NinePConstants.ORDWR);

        await init.ReapAsync("kill");

        await Assert.ThrowsAsync<NinePException>(async () => await client.WriteAsync(file, 0, "x"u8.ToArray()));
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task ADelayedReadFinishingAfterReapDoesNotReachTheGuest()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var (input, toInput) = await init.PipeAsync();
        await init.DupAsync(input, 0);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint inputFid = client.GetNextFid();
        await client.WalkAsync(root, inputFid, ["stdin"]);
        await client.OpenAsync(inputFid, NinePConstants.OREAD);
        Task<Rread> delayed = client.ReadAsync(inputFid, 0, 1);

        await init.ReapAsync("kill");
        await init.WriteAsync(toInput, "x"u8.ToArray());

        await Assert.ThrowsAsync<NinePException>(async () => await delayed);
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task ANewGenerationDoesNotSeeAnOldFid()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient first, Task serving) = await ConnectAsync(init, "one");
        uint root = first.GetNextFid();
        await first.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        await init.ReapAsync("kill");
        first.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
        Process nextInit = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient second, Task next) = await ConnectAsync(nextInit, "two");
        uint secondRoot = second.GetNextFid();
        await second.AttachAsync(secondRoot, NinePConstants.NoFid, "none", "two");

        await Assert.ThrowsAsync<NinePException>(async () => await second.ClunkAsync(100));
        second.Dispose();
        await next.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task AReapedSameProcessGenerationRefusesOldFids()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient first, Task serving) = await ConnectAsync(init, "one");
        uint root = first.GetNextFid();
        await first.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint old = first.GetNextFid();
        await first.WalkAsync(root, old, ["tmp"]);
        await init.ReapAsync("kill");
        first.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<NinePException>(async () => await ConnectAsync(init, "two"));
    }

    [Fact]
    public async Task ClunkClosesTheProcessDescriptorOnce()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);
        await init.CloseAsync(fd);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint file = client.GetNextFid();
        await client.WalkAsync(root, file, ["tmp", "f"]);
        int before = await OpenDescriptorsAsync(init);
        await client.OpenAsync(file, NinePConstants.ORDWR);
        Assert.Equal(before + 1, await OpenDescriptorsAsync(init));
        await client.ClunkAsync(file);
        Assert.Equal(before, await OpenDescriptorsAsync(init));
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task TheHelperMeterEndsAProcessThatCallsTooOften()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient client, Task serving) = await ConnectAsync(init, "one", new WasmLimits(HostCalls: 2));
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        await Assert.ThrowsAsync<NinePException>(async () => await client.WalkAsync(root, 100, ["tmp"]));
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    private static async Task<int> OpenDescriptorsAsync(Process init)
    {
        int listing = await init.OpenAsync("/fd", NinePConstants.OREAD);
        try
        {
            return (await init.DirReadAsync(listing)).Count(entry => !entry.Name.EndsWith("ctl", StringComparison.Ordinal));
        }
        finally
        {
            await init.CloseAsync(listing);
        }
    }

    private static async Task<(NinePClient Client, Task Serving)> ConnectAsync(Process init, string token)
        => await ConnectAsync(init, token, null);

    private static async Task<(NinePClient Client, Task Serving)> ConnectAsync(Process init, string token, WasmLimits? limits)
    {
        int[] pair = Pair();
        var handle = new SafeSocketHandle((IntPtr)pair[0], ownsHandle: true);
        var parent = new Socket(handle);
        var stream = new NetworkStream(parent, ownsSocket: false);
        var server = new WasmNinePServer(init, [], token, limits);
        Task serving = server.ServeAsync(stream, CancellationToken.None);
        var client = new NinePClient(new NetworkStream(new Socket(new SafeSocketHandle((IntPtr)pair[1], ownsHandle: true)), ownsSocket: true));
        await client.VersionAsync(8192, NinePConstants.VersionString9p);
        return (client, serving);
    }

    private static int[] Pair()
    {
        int[] pair = new int[2];
        if (SocketPair(1, 1, 0, pair) != 0)
        {
            throw new InvalidOperationException("socketpair");
        }

        return pair;
    }

    [DllImport("libc", EntryPoint = "socketpair", SetLastError = true)]
    private static extern int SocketPair(int domain, int type, int protocol, int[] pair);
}
