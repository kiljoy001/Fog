using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Rc.Tests.Support;
using NinePSharp.Namespaces;
using NinePSharp.Parser;
using NinePSharp.Server;
using NinePSharp.Server.FileSystem;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// srv(1) and 9fs over a real loopback 9P server: the command dials, posts /srv, and with
// -m mounts the remote root where 9front's srv mounts it.
public sealed class SrvTests : IAsyncLifetime
{
    private readonly FakeHostNetwork host = new();
    private readonly CancellationTokenSource stop = new();
    private TcpListener listener = null!;
    private Task serving = Task.CompletedTask;
    private FogKernel kernel = null!;
    private Process init = null!;

    public async Task InitializeAsync()
    {
        kernel = FogKernel.InMemory(
            new Dictionary<string, ProgramMain>(Commands.Commands.All),
            "glenda",
            host: host,
            console: new FakeHostConsole());
        init = await kernel.BootAsync();
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        serving = ServeAsync();
    }

    public async Task DisposeAsync()
    {
        await stop.CancelAsync();
        listener.Stop();
        try
        {
            await serving;
        }
        catch (OperationCanceledException)
        {
        }

        foreach (Process process in kernel.Processes.Values)
        {
            process.PostNote("kill");
        }
    }

    [Fact]
    public async Task SrvMountsTheDialedTreeAndPostsTheService()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await RunAsync("/bin/srv", "srv", "-n", "-m", $"tcp!127.0.0.1!{port}", "cal", "/n/cal");

        Assert.Equal("world\n", await ReadAsync("/n/cal/hello"));
        await init.StatAsync("/srv/cal");
    }

    [Fact]
    public async Task SrvWithoutMMountsNothing()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await RunAsync("/bin/srv", "srv", "-n", $"tcp!127.0.0.1!{port}", "cal");

        await init.StatAsync("/srv/cal");
        await Assert.ThrowsAsync<SyscallException>(
            async () => await init.OpenAsync("/n/cal/hello", NinePSharp.Constants.NinePConstants.OREAD));
    }

    [Fact]
    public async Task NinefsMountsAtTheGivenMountPoint()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        await RunAsync("/bin/9fs", "9fs", $"tcp!127.0.0.1!{port}", "/n/cal9");

        Assert.Equal("world\n", await ReadAsync("/n/cal9/hello"));
    }

    [SkippableFact]
    public async Task SrvMountsAFrontTree()
    {
        string? address = Environment.GetEnvironmentVariable("FOG_SRV_9FRONT");
        Skip.If(string.IsNullOrWhiteSpace(address), "FOG_SRV_9FRONT is not set");

        await RunAsync("/bin/srv", "srv", "-n", "-m", address, "front", "/n/front");
        await init.StatAsync("/srv/front");

        Assert.Equal("hello 9front\n", await ReadAsync("/n/front/hello"));
    }

    [SkippableFact]
    public async Task NinefsMountsAFrontTree()
    {
        string? address = Environment.GetEnvironmentVariable("FOG_SRV_9FRONT");
        Skip.If(string.IsNullOrWhiteSpace(address), "FOG_SRV_9FRONT is not set");

        await RunAsync("/bin/9fs", "9fs", address, "/n/front9fs");

        Assert.Equal("hello 9front\n", await ReadAsync("/n/front9fs/hello"));
    }

    [SkippableFact]
    public async Task SrvCreatesThroughAFrontTree()
    {
        string? address = Environment.GetEnvironmentVariable("FOG_SRV_9FRONT");
        Skip.If(string.IsNullOrWhiteSpace(address), "FOG_SRV_9FRONT is not set");

        await RunAsync("/bin/srv", "srv", "-n", "-c", "-m", address, "frontc", "/n/frontc");

        int created = await init.CreateAsync("/n/frontc/made", NinePSharp.Constants.NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(created, "made by fog\n"u8.ToArray());
        await init.CloseAsync(created);

        Assert.Equal("made by fog\n", await ReadAsync("/n/frontc/made"));
    }

    [Fact]
    public async Task ConcurrentSrvMountsDoNotRace()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        int count = int.TryParse(Environment.GetEnvironmentVariable("FOG_SRV_MOCK_RACE_COUNT"), out int given) && given > 0 ? given : 32;
        for (int i = 0; i < count; i++)
        {
            int n = i;
            init.Fork(
                RforkFlags.Proc | RforkFlags.Fdg,
                child => child.ExecAsync("/bin/srv", ["srv", "-n", "-m", $"tcp!127.0.0.1!{port}", $"m{n}", $"/n/m{n}"]));
        }

        for (int i = 0; i < count; i++)
        {
            Assert.Equal(string.Empty, (await init.WaitAsync()).Message);
        }

        for (int i = 0; i < count; i++)
        {
            Assert.Equal("world\n", await ReadAsync($"/n/m{i}/hello"));
        }
    }

    [SkippableFact]
    public async Task ConcurrentSrvMountsAndCreatesDoNotRace()
    {
        string? address = Environment.GetEnvironmentVariable("FOG_SRV_9FRONT");
        Skip.If(string.IsNullOrWhiteSpace(address), "FOG_SRV_9FRONT is not set");

        int count = int.TryParse(Environment.GetEnvironmentVariable("FOG_SRV_RACE_COUNT"), out int given) && given > 0 ? given : 8;
        for (int i = 0; i < count; i++)
        {
            int n = i;
            init.Fork(
                RforkFlags.Proc | RforkFlags.Fdg,
                child => child.ExecAsync("/bin/srv", ["srv", "-n", "-c", "-m", address, $"r{n}", $"/n/r{n}"]));
        }

        for (int i = 0; i < count; i++)
        {
            Assert.Equal(string.Empty, (await init.WaitAsync()).Message);
        }

        for (int i = 0; i < count; i++)
        {
            int n = i;
            init.Fork(
                RforkFlags.Proc | RforkFlags.Fdg,
                async child =>
                {
                    int fd = await child.CreateAsync($"/n/r{n}/race{n}", NinePSharp.Constants.NinePConstants.OWRITE, 0b110_110_110);
                    await child.WriteAsync(fd, Encoding.UTF8.GetBytes($"race {n}\n"));
                    await child.CloseAsync(fd);
                    child.Exits(null);
                });
        }

        for (int i = 0; i < count; i++)
        {
            Assert.Equal(string.Empty, (await init.WaitAsync()).Message);
        }

        for (int i = 0; i < count; i++)
        {
            Assert.Equal($"race {i}\n", await ReadAsync($"/n/r{i}/race{i}"));
        }
    }

    [Fact]
    public void EveryMountFlagSetsItsOrderAndMounts()
    {
        SrvCommand.Options options = SrvCommand.ParseFlags(new Arguments(["srv", "-abcCm", "host"]));

        Assert.Equal(MountFlags.Replace | MountFlags.After | MountFlags.Before | MountFlags.Create | MountFlags.Cache, options.Flag);
        Assert.True(options.Domount);
        Assert.True(options.Reallymount);
        Assert.False(options.Usage);
    }

    [Fact]
    public void TheOtherFlagsChooseTheExecTheNoneTheNoauthAndTheSleep()
    {
        SrvCommand.Options options = SrvCommand.ParseFlags(new Arguments(["srv", "-eNrs", "5", "host"]));

        Assert.True(options.Doexec);
        Assert.True(options.Asnone);
        Assert.True(options.Noauth);
        Assert.Equal(5, options.Sleeptime);
        Assert.False(options.Usage);
    }

    [Fact]
    public void QuietMountsWhatItPostsWithoutTheMount()
    {
        SrvCommand.Options options = SrvCommand.ParseFlags(new Arguments(["srv", "-mq", "host"]));

        Assert.True(options.Domount);
        Assert.False(options.Reallymount);
    }

    [Fact]
    public void APlainNIsNoauthAndRDoesNothing()
    {
        SrvCommand.Options options = SrvCommand.ParseFlags(new Arguments(["srv", "-nr", "host"]));

        Assert.True(options.Noauth);
        Assert.False(options.Asnone);
        Assert.False(options.Usage);
    }

    [Fact]
    public void ANonNumberSleepIsZeroAsAtoiGivesIt()
    {
        SrvCommand.Options options = SrvCommand.ParseFlags(new Arguments(["srv", "-s", "x", "host"]));

        Assert.Equal(0, options.Sleeptime);
        Assert.False(options.Usage);
    }

    [Theory]
    [InlineData("srv", "-z", "host")]
    [InlineData("srv", "-s")]
    public void BadFlagsAreUsage(params string[] argv) => Assert.True(SrvCommand.ParseFlags(new Arguments(argv)).Usage);

    private async Task<string> ReadAsync(string path)
    {
        int fd = await init.OpenAsync(path, NinePSharp.Constants.NinePConstants.OREAD);
        ReadOnlyMemory<byte> read = await init.ReadAsync(fd, 64);
        await init.CloseAsync(fd);
        return Encoding.UTF8.GetString(read.Span);
    }

    private async Task RunAsync(string program, params string[] argv)
    {
        init.Fork(RforkFlags.Proc | RforkFlags.Fdg, child => child.ExecAsync(program, argv));
        Waitmsg status = await init.WaitAsync();
        Assert.Equal(string.Empty, status.Message);
    }

    private async Task ServeAsync()
    {
        var root = new NinePDir("/");
        root.AddChild(new NinePFile("hello", "world\n"u8.ToArray()));
        var dispatcher = new NinePFSDispatcher(NullLogger<NinePFSDispatcher>.Instance, new FileSystemBackend(root));
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _ = Task.Run(
                async () =>
                {
                    using (client)
                    {
                        await using NetworkStream stream = client.GetStream();
                        await new NinePConnectionProcessor(NullLogger.Instance, dispatcher)
                            .ProcessStreamAsync(stream, null, new NinePConnectionProcessor.ClientSession(), stop.Token);
                    }
                },
                CancellationToken.None);
        }
    }
}
