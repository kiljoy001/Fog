using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Rc;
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
    private readonly List<(string Kind, string? Aname)> seen = [];
    private readonly FakeHostNetwork host = new();
    private readonly CancellationTokenSource stop = new();
    private TcpListener listener = null!;
    private Task serving = Task.CompletedTask;
    private FogKernel kernel = null!;
    private Process init = null!;

    public async Task InitializeAsync()
    {
        kernel = FogKernel.InMemory(
            new Dictionary<string, ProgramMain>(Commands.Commands.All) { ["rc"] = RcProgram.MainAsync },
            "glenda",
            host: host,
            console: new FakeHostConsole());
        init = await kernel.BootAsync();
        int rcDirectory = await init.CreateAsync("/root/rc/lib", NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_111);
        await init.CloseAsync(rcDirectory);
        int rcmain = await init.CreateAsync("/root/rc/lib/rcmain", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(rcmain, Encoding.UTF8.GetBytes(RcProgram.Rcmain));
        await init.CloseAsync(rcmain);
        int userDirectory = await init.CreateAsync("/root/usr/glenda", NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_111);
        await init.CloseAsync(userDirectory);
        for (int i = 0; i < 3; i++)
        {
            await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        }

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
        seen.Clear();
        await RunAsync("/bin/srv", "srv", "-n", "-m", $"tcp!127.0.0.1!{port}", "cal", "/n/cal");

        Assert.Equal("world\n", await ReadAsync("/n/cal/hello"));
        await init.StatAsync("/srv/cal");
        Assert.DoesNotContain(seen, item => item.Kind == "auth");
        Assert.NotEmpty(seen);
        Assert.All(seen.Where(item => item.Kind == "attach"), item => Assert.Equal(string.Empty, item.Aname));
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
    public void DialAddressAddsTheNetworkAndDefaultService()
    {
        Assert.Equal("net!host!9fs", SrvCommand.DialAddress("host"));
        Assert.Equal("tcp!host!9fs", SrvCommand.DialAddress("tcp!host"));
        Assert.Equal("tcp!host!564", SrvCommand.DialAddress("tcp!host!564"));
    }

    [Fact]
    public void NinefsTurnsOneAndTwoArgumentsIntoTheSrvForms()
    {
        MethodInfo ninefs = typeof(SrvCommand).GetMethod("Ninefs", BindingFlags.Static | BindingFlags.NonPublic)!;

        Assert.Equal(["srv", "-m", "host"], (IReadOnlyList<string>)ninefs.Invoke(null, [new[] { "9fs", "host" }])!);
        Assert.Equal(["srv", "-m", "host", "host", "/n/mnt"], (IReadOnlyList<string>)ninefs.Invoke(null, [new[] { "9fs", "host", "/n/mnt" }])!);
        Assert.Equal(["9fs", "a", "b", "c"], (IReadOnlyList<string>)ninefs.Invoke(null, [new[] { "9fs", "a", "b", "c" }])!);
    }

    [Fact]
    public async Task PostAsyncReportsCreateAndWriteErrorsAndClosesItsFile()
    {
        MethodInfo post = typeof(SrvCommand).GetMethod("PostAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        int before = DescriptorCount();

        Exception? writeError = await Record.ExceptionAsync(() => (Task)post.Invoke(null, [init, "/srv/writefail", 9999])!);

        SyscallException syscallError = Assert.IsType<SyscallException>(writeError);
        Assert.StartsWith("write: ", syscallError.Message, StringComparison.Ordinal);
        Assert.Equal(before, DescriptorCount());
        int fd = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        before = DescriptorCount();
        await (Task)post.Invoke(null, [init, "/srv/postedref", fd])!;
        Assert.Equal(before, DescriptorCount());
        await init.CloseAsync(fd);
    }

    [Fact]
    public async Task BecomeNoneWritesNoneAndClosesItsDescriptor()
    {
        MethodInfo become = typeof(SrvCommand).GetMethod("BecomeNoneAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        int before = DescriptorCount();

        await (Task)become.Invoke(null, [init])!;

        Assert.Equal("none", init.User);
        Assert.Equal(before, DescriptorCount());
    }

    [Fact]
    public async Task ExecCatEchoesThroughTheCommandPipe()
    {
        var (error, exit) = await CaptureAsync(["srv", "-e", "-n", "/bin/cat"]);

        Assert.Equal(string.Empty, error);
        Assert.Equal(string.Empty, exit.Message);
        int connection = await init.OpenAsync("/srv/cat", NinePConstants.ORDWR);
        await init.WriteAsync(connection, "ping\n"u8.ToArray());
        string reply = Encoding.ASCII.GetString((await init.ReadAsync(connection, 16).AsTask().WaitAsync(TimeSpan.FromSeconds(3))).Span);
        Assert.Equal("ping\n", reply);
        await init.CloseAsync(connection);
    }

    [Fact]
    public async Task ExecPwdClosesTheParentsPipeEndForEof()
    {
        var (error, exit) = await CaptureAsync(["srv", "-e", "-n", "/bin/pwd"]);

        Assert.Equal(string.Empty, error);
        Assert.Equal(string.Empty, exit.Message);
        Waitmsg childStatus = await init.WaitAsync().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(childStatus.Message == string.Empty, $"child status {childStatus.Message}");
        int connection = await init.OpenAsync("/srv/pwd", NinePConstants.OREAD);
        string output = string.Empty;
        while (true)
        {
            ReadOnlyMemory<byte> read = await init.ReadAsync(connection, 256).AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            if (read.IsEmpty)
            {
                break;
            }

            output += Encoding.UTF8.GetString(read.Span);
        }

        Assert.EndsWith("\n", output, StringComparison.Ordinal);
        await init.CloseAsync(connection);
    }

    [Fact]
    public async Task ExecClosesTheCommandPipeEndsInTheChildAndForwardsArguments()
    {
        var captured = new TaskCompletionSource<(string[] Args, int[] Fds)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var programs = new Dictionary<string, ProgramMain>(Commands.Commands.All)
        {
            ["rc"] = (child, argv) =>
            {
                int[] fds = [.. child.Kernel.Table.Get(child.Pid).Descriptors.Snapshot().Select(slot => slot.Number).Order()];
                captured.TrySetResult(([.. argv], fds));
                child.Exits(null);
                return Task.CompletedTask;
            },
        };
        FogKernel kernel = FogKernel.InMemory(programs, "glenda", host: host, console: new FakeHostConsole());
        Process process = await kernel.BootAsync();
        for (int i = 0; i < 3; i++)
        {
            await process.OpenAsync("/dev/null", NinePConstants.ORDWR);
        }

        MethodInfo connect = typeof(SrvCommand).GetMethod("ConnectCommandAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        int second = await (Task<int>)connect.Invoke(null, [process, "cmd"])!;
        (string[] args, int[] fds) = await captured.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(["rc", "-c", "cmd"], args);
        Assert.Equal([0, 1, 2], fds);
        await process.CloseAsync(second);
    }

    [Fact]
    public async Task ExecCommandSeesRcAsItsName()
    {
        var (error, exit) = await CaptureAsync(["srv", "-e", "-n", "echo $rcname"]);

        Assert.Equal(string.Empty, error);
        Assert.Equal(string.Empty, exit.Message);
        int connection = await init.OpenAsync("/srv/echo $rcname", NinePConstants.OREAD);
        string output = Encoding.UTF8.GetString((await init.ReadAsync(connection, 256)).Span);
        await init.CloseAsync(connection);
        Assert.Equal("rc\n", output);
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
    [InlineData("a", MountFlags.After)]
    [InlineData("b", MountFlags.Before)]
    [InlineData("c", MountFlags.Create)]
    [InlineData("C", MountFlags.Cache)]
    public void EachMountFlagAloneSetsItsOrderAndMounts(string flag, MountFlags expected)
    {
        SrvCommand.Options single = SrvCommand.ParseFlags(new Arguments(["srv", "-" + flag, "host"]));
        SrvCommand.Options repeated = SrvCommand.ParseFlags(new Arguments(["srv", "-" + flag + flag, "host"]));

        Assert.Equal(MountFlags.Replace | expected, single.Flag);
        Assert.True(single.Domount);
        Assert.True(single.Reallymount);
        Assert.Equal(single.Flag, repeated.Flag);
    }

    [Fact]
    public void PlainArgumentsDefaultEveryFlagOff()
    {
        SrvCommand.Options options = SrvCommand.ParseFlags(new Arguments(["srv", "host"]));

        Assert.Equal(new SrvCommand.Options(MountFlags.Replace, false, false, false, false, false, 0, false), options);
        Assert.True(SrvCommand.ParseFlags(new Arguments(["srv", "-m", "host"])).Domount);
        Assert.True(SrvCommand.ParseFlags(new Arguments(["srv", "-m", "host"])).Reallymount);
    }

    [Fact]
    public void PrivateAddressHelpersSplitOnSlashAndBang()
    {
        MethodInfo last = typeof(SrvCommand).GetMethod("LastElement", BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo after = typeof(SrvCommand).GetMethod("AfterNetwork", BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo hangup = typeof(SrvCommand).GetMethod("IsHangup", BindingFlags.Static | BindingFlags.NonPublic)!;

        Assert.Equal("host", last.Invoke(null, ["tcp!a/b/host"]));
        Assert.Equal("tcp!host!9fs", last.Invoke(null, ["tcp!host!9fs"]));
        Assert.Equal("host!564", after.Invoke(null, ["tcp!host!564"]));
        Assert.Equal("host!564", after.Invoke(null, ["tcp!host!564"]));
        Assert.Equal("564", after.Invoke(null, ["host!564"]));
        Assert.Equal("address", after.Invoke(null, ["address"]));
        Assert.Equal(true, hangup.Invoke(null, ["Hangup now"]));
        Assert.Equal(true, hangup.Invoke(null, ["channel hungup"]));
        Assert.Equal(true, hangup.Invoke(null, ["connection timed out"]));
        Assert.Equal(false, hangup.Invoke(null, ["connection refused"]));
    }

    [Fact]
    public async Task UsageAndBadArgumentsWriteUsageAndExit()
    {
        await AssertUsageAsync([], "usage: srv ");
        await AssertUsageAsync(["srv"], "usage: srv ");
        await AssertUsageAsync(["9fs"], "usage: 9fs ");
        await AssertUsageAsync(["srv", "-z", "host"], "usage: srv ");
        await AssertUsageAsync(["srv", "-s"], "usage: srv ");
        await AssertUsageAsync(["srv", "-a", "-b", "host"], "usage: srv ");
        await AssertUsageAsync(["srv", "host", "x", "y", "z"], "usage: srv ");
    }

    [Fact]
    public async Task RestCountOneMountsAtTheNetworkDerivedPoint()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";
        await RunAsync("/bin/srv", "srv", "-n", "-m", address);

        Assert.Equal("world\n", await ReadAsync("/n/127.0.0.1!" + port + "/hello"));
        await init.StatAsync("/srv/" + address);
    }

    [Fact]
    public async Task RestCountTwoWithMountUsesTheDerivedPointAndServiceName()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";
        await RunAsync("/bin/srv", "srv", "-n", "-m", address, "caltwo");

        Assert.Equal("world\n", await ReadAsync("/n/127.0.0.1!" + port + "/hello"));
        await init.StatAsync("/srv/caltwo");
    }

    [Fact]
    public async Task ExistingServiceWithMountReusesItWithoutDialing()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";
        await RunAsync("/bin/srv", "srv", "-n", address, "cal");
        await RunAsync("/bin/srv", "srv", "-n", "-m", address, "cal", "/n/calreuse");

        Assert.Equal("world\n", await ReadAsync("/n/calreuse/hello"));
    }

    [Fact]
    public async Task ExistingServiceWithoutMountSaysItAlreadyExists()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";
        await RunAsync("/bin/srv", "srv", "-n", address, "cal");

        var (error, exit) = await CaptureAsync(["srv", "-n", address, "cal"]);

        Assert.Equal("srv: /srv/cal already exists\n", error);
        Assert.Equal(string.Empty, exit.Message);
    }

    [Fact]
    public async Task ExistingServiceThatCannotOpenIsRemovedAndReplacedOnMount()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";
        await init.CloseAsync(await init.CreateAsync("/tmp/ro", NinePConstants.OWRITE, 0b110_110_110));
        int ro = await init.OpenAsync("/tmp/ro", NinePConstants.OREAD);
        int srvFile = await init.CreateAsync("/srv/calbad", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(srvFile, Encoding.UTF8.GetBytes(ro.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        await init.CloseAsync(srvFile);

        await RunAsync("/bin/srv", "srv", "-n", "-m", address, "calbad", "/n/calbad");

        Assert.Equal("world\n", await ReadAsync("/n/calbad/hello"));
    }

    [Fact]
    public async Task ExecFlagRunsTheCommandAsTheConnection()
    {
        var (error, exit) = await CaptureAsync(["srv", "-e", "-n", "command"]);

        Assert.Equal(string.Empty, error);
        Assert.Equal(string.Empty, exit.Message);
        await init.StatAsync("/srv/command");
    }

    [Fact]
    public async Task SleepFlagSaysSleepAndDelaysPosting()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var (error, exit) = await CaptureAsync(["srv", "-n", "-s", "1", address, "cal"]);

        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(900), $"sleep lasted {stopwatch.Elapsed}");
        Assert.Equal("sleep...\n", error);
        Assert.Equal(string.Empty, exit.Message);
        await init.StatAsync("/srv/cal");
    }

    [Fact]
    public async Task PostCreateFailureIsTheCommandsServiceError()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";
        string name = new('x', 130);

        var (error, exit) = await CaptureAsync(["srv", "-n", address, name]);

        Assert.StartsWith("srv " + address + ": create(/srv/", error, StringComparison.Ordinal);
        Assert.EndsWith("\n", error, StringComparison.Ordinal);
        Assert.Equal("srv: error", exit.Message);
    }

    [Fact]
    public async Task DialFailureIsTheCommandsDialStatus()
    {
        var (error, exit) = await CaptureAsync(["srv", "-n", "tcp!127.0.0.1!1"]);

        Assert.StartsWith("srv: dial tcp!127.0.0.1!1: ", error, StringComparison.Ordinal);
        Assert.Equal("dial", exit.Message);
    }

    [Fact]
    public async Task MountFailureIsTheCommandsMountStatus()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";

        seen.Clear();
        var (error, exit) = await CaptureAsync(["srv", "-n", "-m", address, "cal", "/dev/null"]);

        Assert.StartsWith($"srv {address}: mount failed: ", error, StringComparison.Ordinal);
        Assert.Equal("mount", exit.Message);
        Assert.Equal(1, seen.Count(item => item.Kind == "attach"));
    }

    [Fact]
    public async Task HangupOnFirstMountRetriesWithAFreshConnection()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";
        (int pipeRead, int pipeWrite) = await init.PipeAsync();
        int stale = await init.CreateAsync("/srv/calhang", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(stale, Encoding.UTF8.GetBytes(pipeRead.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        await init.CloseAsync(stale);
        await init.CloseAsync(pipeWrite);

        await RunAsync("/bin/srv", "srv", "-n", "-m", address, "calhang", "/n/calhang");

        Assert.Equal("world\n", await ReadAsync("/n/calhang/hello"));
    }

    [Fact]
    public async Task NoneFlagBecomesNoneAndMounts()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";

        var (error, exit) = await CaptureAsync(["srv", "-N", "-n", "-m", address, "calnone", "/n/calnone"]);

        Assert.Equal(string.Empty, error);
        Assert.Equal(string.Empty, exit.Message);
        Assert.Equal("none", init.User);
        Assert.Equal("world\n", await ReadAsync("/n/calnone/hello"));
    }

    [Fact]
    public async Task NoneFlagFailureIsTheCommandsBecomeNoneStatus()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";
        await init.UnmountAsync(null, "/dev");

        var (error, exit) = await CaptureAsync(["srv", "-N", "-n", "-m", address, "calnone", "/n/calnone"]);

        Assert.StartsWith("srv: can't become none: ", error, StringComparison.Ordinal);
        Assert.Equal("becomenone", exit.Message);
    }

    [Fact]
    public async Task QuietFlagPostsWithoutMounting()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";

        var (error, exit) = await CaptureAsync(["srv", "-q", "-n", address, "calq"]);

        Assert.Equal(string.Empty, error);
        Assert.Equal(string.Empty, exit.Message);
        await init.StatAsync("/srv/calq");
        await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync($"/n/127.0.0.1!{port}/hello", NinePConstants.OREAD));
    }

    [Fact]
    public async Task MountWithoutNoauthUsesAmount0AndMounts()
    {
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        string address = $"tcp!127.0.0.1!{port}";

        seen.Clear();
        await RunAsync("/bin/srv", "srv", "-m", address, "calauth", "/n/calauth");

        Assert.Equal("world\n", await ReadAsync("/n/calauth/hello"));
        Assert.Contains(seen, item => item.Kind == "auth" && item.Aname == string.Empty);
        Assert.Contains(seen, item => item.Kind == "attach" && item.Aname == string.Empty);
    }

    [Theory]
    [InlineData("srv", "-z", "host")]
    [InlineData("srv", "-s")]
    public void BadFlagsAreUsage(params string[] argv) => Assert.True(SrvCommand.ParseFlags(new Arguments(argv)).Usage);

    private async Task AssertUsageAsync(string[] argv, string prefix)
    {
        var (error, exit) = await CaptureAsync(argv);

        Assert.StartsWith(prefix, error, StringComparison.Ordinal);
        Assert.Equal("usage", exit.Message);
    }

    private async Task<(string Error, ExitException Exit)> CaptureAsync(string[] argv)
    {
        string path = "/tmp/srv-err-" + Guid.NewGuid().ToString("N");
        int file = await init.CreateAsync(path, NinePConstants.OWRITE, 0b110_110_110);
        await init.DupAsync(file, 2);
        await init.CloseAsync(file);
        ExitException exit;
        try
        {
            await SrvCommand.MainAsync(init, argv);
            throw new Xunit.Sdk.XunitException("srv did not exit");
        }
        catch (ExitException caught)
        {
            exit = caught;
        }

        int read = await init.OpenAsync(path, NinePConstants.OREAD);
        string error = Encoding.UTF8.GetString((await init.ReadAsync(read, 8192)).Span);
        await init.CloseAsync(read);
        return (error, exit);
    }

    private int DescriptorCount()
        => init.Kernel.Table.Get(init.Pid).Descriptors.Snapshot().Count;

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
        var dispatcher = new RecordingDispatcher(new NinePFSDispatcher(NullLogger<NinePFSDispatcher>.Instance, new FileSystemBackend(root)), seen);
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

    private sealed class RecordingDispatcher(INinePFSDispatcher inner, List<(string Kind, string? Aname)> seen)
        : INinePFSDispatcher, INinePSessionLifecycle
    {
        public Task<object> DispatchAsync(string sessionId, NinePMessage message, NinePDialect dialect, X509Certificate2? certificate = null)
        {
            if (message is NinePMessage.MsgTauth auth)
            {
                lock (seen)
                {
                    seen.Add(("auth", auth.Item.Aname));
                }
            }

            if (message is NinePMessage.MsgTattach attach)
            {
                lock (seen)
                {
                    seen.Add(("attach", attach.Item.Aname));
                }
            }

            return inner.DispatchAsync(sessionId, message, dialect, certificate);
        }

        public Task CloseSessionAsync(string sessionId)
            => inner is INinePSessionLifecycle lifecycle ? lifecycle.CloseSessionAsync(sessionId) : Task.CompletedTask;
    }
}
