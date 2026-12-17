using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Rc;
using NinePSharp.Fog.Rc.Tests.Support;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// rimport against the .coin host: rcpu, dp9ik through factotum, exportfs on the far end,
// and the mounted tree read back.  The host, user and password come from the environment;
// without them the test skips, as the network is not part of the ordinary suite.
public sealed class RimportTests : IAsyncLifetime
{
    private readonly FakeHostNetwork host = new();
    private readonly FakeHostConsole console = new();
    private FogKernel kernel = null!;
    private Process init = null!;

    private static string Target => Environment.GetEnvironmentVariable("FOG_RIMPORT_HOST") ?? "tcp!192.168.2.202!17019";

    private static string User => Environment.GetEnvironmentVariable("FOG_RIMPORT_USER") ?? "scott";

    private static string? Password => Environment.GetEnvironmentVariable("FOG_RIMPORT_PASS");

    private static string Tree => Environment.GetEnvironmentVariable("FOG_RIMPORT_TREE") ?? "/lib/ndb";

    private static string File => Environment.GetEnvironmentVariable("FOG_RIMPORT_FILE") ?? "common";

    private static string Auth => Environment.GetEnvironmentVariable("FOG_RIMPORT_AUTH") ?? "tcp!192.168.2.249!567";

    public async Task InitializeAsync()
    {
        var programs = new Dictionary<string, ProgramMain>(Commands.Commands.All) { ["rc"] = RcProgram.MainAsync };
        kernel = FogKernel.InMemory(programs, User, console: console);
        init = await kernel.BootAsync();
        for (int i = 0; i < 3; i++)
        {
            await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        }

        await MkdirAsync("/root/rc/lib");
        await WriteAsync("/root/rc/lib/rcmain", RcProgram.Rcmain);
        await MkdirAsync($"/root/usr/{User}");
        await MkdirAsync("/tmp/coin");
        await MkdirAsync("/tmp/coin2");
    }

    public Task DisposeAsync()
    {
        foreach (Process process in kernel.Processes.Values)
        {
            process.PostNote("kill");
        }

        return Task.CompletedTask;
    }

    [SkippableFact(Timeout = 90000)]
    public async Task RimportMountsTheCoinHostsTree()
    {
        Skip.If(string.IsNullOrEmpty(Password), "FOG_RIMPORT_PASS is not set");

        init.Fork(
            RforkFlags.Proc | RforkFlags.Fdg,
            child => child.ExecAsync("/bin/auth/factotum", ["auth/factotum", "-n", "-p", "-s", "factotum", "-a", Auth]));
        Assert.Equal(string.Empty, (await init.WaitAsync().WaitAsync(TimeSpan.FromSeconds(10))).Message);
        int ctl = await init.OpenAsync("/mnt/factotum/ctl", NinePConstants.OWRITE);
        await init.WriteAsync(ctl, Encoding.UTF8.GetBytes($"key proto=dp9ik user={User} dom=rentonsoftworks.coin !password={Password}\n"));
        await init.CloseAsync(ctl);

        init.Fork(
            RforkFlags.Proc | RforkFlags.Fdg,
            child => child.ExecAsync(
                "/bin/rimport",
                ["rimport", "-s", "coin", "-u", User, "-k", "dom=rentonsoftworks.coin", Target, Tree, "/tmp/coin"]));
        Assert.Equal(string.Empty, (await init.WaitAsync().WaitAsync(TimeSpan.FromSeconds(60))).Message);

        await init.StatAsync("/tmp/coin");
        int fd = await init.OpenAsync($"/tmp/coin/{File}", NinePConstants.OREAD);
        ReadOnlyMemory<byte> read = await init.ReadAsync(fd, 65536);
        await init.CloseAsync(fd);
        Assert.Contains("tcp=9fs", Encoding.UTF8.GetString(read.Span));
        await init.StatAsync("/srv/coin");
        int posted = await init.OpenAsync("/srv/coin", NinePConstants.ORDWR);
        await init.MountAsync(posted, -1, "/tmp/coin2", NinePSharp.Namespaces.MountFlags.Replace, string.Empty);
        int again = await init.OpenAsync("/tmp/coin2/common", NinePConstants.OREAD);
        ReadOnlyMemory<byte> reread = await init.ReadAsync(again, 65536);
        await init.CloseAsync(again);
        Assert.Contains("tcp=9fs", Encoding.UTF8.GetString(reread.Span));
    }

    [Fact]
    public void FlagsGiveTheMountOrderAndTheRest()
    {
        Rimport.Options options = Rimport.Parse(
            ["rimport", "-acCnq", "-s", "/srv/coin", "-u", "glenda", "-k", "dom=rentonsoftworks.coin", "-p", "-t", "5", "host", "/tree", "/mnt"]);

        Assert.Equal(MountFlags.Replace | MountFlags.After | MountFlags.Create | MountFlags.Cache, options.Flag);
        Assert.True(options.Quiet);
        Assert.True(options.Aan);
        Assert.Equal("coin", options.Service);
        Assert.Equal("glenda", options.User);
        Assert.Equal("dom=rentonsoftworks.coin", options.Keyspec);
        Assert.Equal(5, options.Timeout);
        Assert.Equal("host", options.Host);
        Assert.Equal("/tree", options.Tree);
        Assert.Equal("/mnt", options.MountPoint);
        Assert.False(options.Usage);
    }

    [Fact]
    public void TwoArgumentsMountTheTreeOnItself()
    {
        Rimport.Options options = Rimport.Parse(["rimport", "host", "/tree"]);

        Assert.Equal(MountFlags.Replace, options.Flag);
        Assert.Equal(0, options.Timeout);
        Assert.Equal("/tree", options.MountPoint);
        Assert.False(options.Usage);
    }

    [Fact]
    public void ANonNumberTimeoutIsZeroAsAtoiGivesIt()
    {
        Rimport.Options options = Rimport.Parse(["rimport", "-t", "x", "host", "/tree"]);

        Assert.Equal(0, options.Timeout);
        Assert.False(options.Usage);
    }

    [Theory]
    [InlineData("rimport")]
    [InlineData("rimport", "host")]
    [InlineData("rimport", "host", "/tree", "/mnt", "extra")]
    [InlineData("rimport", "-a", "-b", "host", "/tree")]
    [InlineData("rimport", "-z", "host", "/tree")]
    [InlineData("rimport", "-s")]
    [InlineData("rimport", "-u")]
    [InlineData("rimport", "-k")]
    [InlineData("rimport", "-t")]
    public void BadFlagsOrArgumentsAreUsage(params string[] argv) => Assert.True(Rimport.Parse(argv).Usage);

    [Theory]
    [InlineData("/srv/coin", "coin")]
    [InlineData("coin", "coin")]
    [InlineData("/", "")]
    public void TheServiceIsTheLastElementOfItsName(string name, string expected) => Assert.Equal(expected, Rimport.ServiceName(name));

    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("", "''")]
    [InlineData("a b", "'a b'")]
    [InlineData("it's", "'it''s'")]
    [InlineData("a#b", "'a#b'")]
    public void RcQuotesOnlyWhatNeedsIt(string word, string expected) => Assert.Equal(expected, Rimport.Quote(word));

    [Fact]
    public void TheScriptExportsTheQuotedTree()
    {
        Assert.Equal("exec /bin/exportfs -r /lib/ndb\n", Rimport.Script("/lib/ndb"));
        Assert.Equal("exec /bin/exportfs -r '/a b'\n", Rimport.Script("/a b"));
    }

    [Fact]
    public void TheKeysNameTheProtocolTheUserAndTheKeyPattern()
    {
        Assert.Equal("proto=p9any role=client", Rimport.Keys(string.Empty, string.Empty));
        Assert.Equal("proto=p9any role=client user=glenda", Rimport.Keys("glenda", string.Empty));
        Assert.Equal("proto=p9any role=client dom=x", Rimport.Keys(string.Empty, "dom=x"));
        Assert.Equal("proto=p9any role=client user=glenda dom=x", Rimport.Keys("glenda", "dom=x"));
    }

    [Fact]
    public async Task TheCommandDialAuthTlsPostAndMountRunThroughItsTransport()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        int[] before = DescriptorNumbers(init);
        int? mounted = null;
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, _, _, _) => Task.FromResult<Stream>(new TrackingStream()),
            Mount = (_, fd, _, _) =>
            {
                mounted = fd;
                return Task.CompletedTask;
            },
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "-q", "-s", "coin", "host", "/tree"], transport));

        Assert.Equal(string.Empty, exit.Message);
        Assert.NotNull(mounted);
        Assert.Equal(before.Append(mounted!.Value).Order().ToArray(), DescriptorNumbers(init));
        int posted = await init.OpenAsync("/srv/coin", NinePConstants.ORDWR);
        await init.CloseAsync(posted);
    }

    [Fact]
    public async Task PostingAServiceReplacesAnExistingFile()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        int existing = await init.CreateAsync("/srv/coin", NinePConstants.OWRITE, 0b110_110_110);
        await init.CloseAsync(existing);
        int? mounted = null;
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, _, _, _) => Task.FromResult<Stream>(new TrackingStream()),
            Mount = (_, fd, _, _) =>
            {
                mounted = fd;
                return Task.CompletedTask;
            },
        };

        await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "-s", "coin", "host", "/tree"], transport));

        int posted = await init.OpenAsync("/srv/coin", NinePConstants.ORDWR);
        await init.CloseAsync(posted);
    }

    [Fact]
    public async Task ADialFailureIsTheCommandsDialStatus()
    {
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromException<int>(new SyscallException("no route")),
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.Equal("dial: no route", exit.Message);
    }

    [Fact]
    public async Task AnAuthFailureIsTheCommandsAuthProxyStatus()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromException<AuthInfo>(new SyscallException("bad key")),
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.Equal("auth_proxy", exit.Message);
        await AssertClosedAsync(data);
    }

    [Fact]
    public async Task ATlsFailureIsTheCommandsTlsStatus()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        Process? holder = null;
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, process, _, _) =>
            {
                holder = process;
                return Task.FromException<Stream>(new IOException("tls broke"));
            },
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.Equal("tls", exit.Message);
        Assert.NotNull(holder);
        Assert.Contains("kill", await NoteAsync(holder.Pid), StringComparison.Ordinal);
        await AssertClosedAsync(data);
    }

    [Fact]
    public async Task AScriptSendFailureIsTheCommandsSendscriptStatus()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, _, _, _) => Task.FromResult<Stream>(new FailingStream()),
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.Equal("sendscript", exit.Message);
        await AssertClosedAsync(data);
    }

    [Fact]
    public async Task AMountFailureIsTheCommandsMountStatus()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, _, _, _) => Task.FromResult<Stream>(new MemoryStream()),
            Mount = (_, _, _, _) => Task.FromException(new SyscallException("mount broke")),
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.Equal("mount", exit.Message);
    }

    [Fact]
    public async Task BadArgumentsAreTheCommandsUsage()
    {
        var transport = new FakeTransport();

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport"], transport));

        Assert.Equal("usage", exit.Message);
    }

    [Fact]
    public async Task AFailedAanIsTheCommandsAanStatus()
    {
        var transport = new FakeTransport();

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "-p", "host", "/tree"], transport));

        Assert.Equal("aan", exit.Message);
    }

    [Theory]
    [InlineData('a', (int)MountFlags.After)]
    [InlineData('b', (int)MountFlags.Before)]
    [InlineData('c', (int)MountFlags.Create)]
    [InlineData('C', (int)MountFlags.Cache)]
    public void EachMountOrderTableEntrySetsItsFlag(char flag, int expected)
    {
        Rimport.Options options = Rimport.Parse(["rimport", $"-{flag}", "host", "/tree"]);

        Assert.Equal(MountFlags.Replace | (MountFlags)expected, options.Flag);
        Assert.False(options.Usage);
    }

    [Fact]
    public void TheNoOpQuietAndAanTableEntriesChangeOnlyTheirOwnField()
    {
        Rimport.Options none = Rimport.Parse(["rimport", "-n", "host", "/tree"]);
        Rimport.Options quiet = Rimport.Parse(["rimport", "-q", "host", "/tree"]);
        Rimport.Options aan = Rimport.Parse(["rimport", "-p", "host", "/tree"]);

        Assert.Equal(MountFlags.Replace, none.Flag);
        Assert.False(none.Quiet);
        Assert.False(none.Aan);
        Assert.True(quiet.Quiet);
        Assert.True(aan.Aan);
    }

    [Fact]
    public void TheValueTableEntriesConsumeTheNextArgument()
    {
        Rimport.Options options = Rimport.Parse(
            ["rimport", "-s", "/srv/coin", "-u", "glenda", "-k", "dom=x", "-t", "7", "host", "/tree"]);

        Assert.Equal("coin", options.Service);
        Assert.Equal("glenda", options.User);
        Assert.Equal("dom=x", options.Keyspec);
        Assert.Equal(7, options.Timeout);
    }

    [Fact]
    public void UsageArgumentsStillLeaveTheEmptyHostAndTree()
    {
        Rimport.Options none = Rimport.Parse(["rimport"]);
        Rimport.Options one = Rimport.Parse(["rimport", "host"]);

        Assert.Equal(string.Empty, none.Host);
        Assert.Equal(string.Empty, none.Tree);
        Assert.Equal(string.Empty, none.MountPoint);
        Assert.Equal("host", one.Host);
        Assert.Equal(string.Empty, one.Tree);
        Assert.Equal(string.Empty, one.MountPoint);
    }

    [Fact]
    public void TheUnsetValueFieldsAreEmpty()
    {
        Rimport.Options options = Rimport.Parse(["rimport", "host", "/tree"]);

        Assert.Equal(string.Empty, options.Service);
        Assert.Equal(string.Empty, options.User);
        Assert.Equal(string.Empty, options.Keyspec);
        Assert.False(options.Quiet);
        Assert.False(options.Aan);
        Assert.Equal(0, options.Timeout);
    }

    [Fact]
    public void AFlagNotInTheTableIsUsage()
    {
        Assert.True(Rimport.Parse(["rimport", "-z", "host", "/tree"]).Usage);
    }

    [Fact]
    public void MissingFlagValuesLeaveEmptyFieldsAndUsage()
    {
        Rimport.Options service = Rimport.Parse(["rimport", "-s"]);
        Rimport.Options user = Rimport.Parse(["rimport", "-u"]);
        Rimport.Options keys = Rimport.Parse(["rimport", "-k"]);
        Rimport.Options timeout = Rimport.Parse(["rimport", "-t"]);

        Assert.True(service.Usage);
        Assert.Equal(string.Empty, service.Service);
        Assert.Equal(string.Empty, user.User);
        Assert.Equal(string.Empty, keys.Keyspec);
        Assert.Equal(0, timeout.Timeout);
        Assert.True(timeout.Usage);
    }

    [Fact]
    public async Task AFailedAanWritesItsMessageAndStatus()
    {
        var (error, exit) = await RunCapturingErrorAsync(new FakeTransport(), ["rimport", "-p", "host", "/tree"]);

        Assert.Equal("rimport: -p: aan is not in this Fog\n", error);
        Assert.Equal("aan", exit.Message);
    }

    [Fact]
    public async Task UsageWritesTheUsageAndExitsUsage()
    {
        var (error, exit) = await RunCapturingErrorAsync(new FakeTransport(), ["rimport"]);

        Assert.StartsWith("usage: rimport ", error, StringComparison.Ordinal);
        Assert.Equal("usage", exit.Message);
    }

    [Fact]
    public async Task ADialFailureWritesItsMessageAndStatus()
    {
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromException<int>(new SyscallException("no route")),
        };

        var (error, exit) = await RunCapturingErrorAsync(transport, ["rimport", "host", "/tree"]);

        Assert.Equal("rimport: dial host: no route\n", error);
        Assert.Equal("dial: no route", exit.Message);
    }

    [Fact]
    public async Task AQuietDialFailureWritesNothing()
    {
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromException<int>(new SyscallException("no route")),
        };

        var (error, exit) = await RunCapturingErrorAsync(transport, ["rimport", "-q", "host", "/tree"]);

        Assert.Equal(string.Empty, error);
        Assert.Equal(string.Empty, exit.Message);
    }

    [Fact]
    public async Task AnAuthFailureWritesItsMessageAndStatus()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromException<AuthInfo>(new SyscallException("bad key")),
        };

        var (error, exit) = await RunCapturingErrorAsync(transport, ["rimport", "host", "/tree"]);

        Assert.Equal("rimport: auth_proxy: bad key\n", error);
        Assert.Equal("auth_proxy", exit.Message);
    }

    [Fact]
    public async Task ATlsFailureWritesItsMessageAndStatus()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, _, _, _) => Task.FromException<Stream>(new IOException("tls broke")),
        };

        var (error, exit) = await RunCapturingErrorAsync(transport, ["rimport", "host", "/tree"]);

        Assert.Equal("rimport: tls: tls broke\n", error);
        Assert.Equal("tls", exit.Message);
    }

    [Fact]
    public async Task AScriptSendFailureWritesItsMessageAndStatus()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, _, _, _) => Task.FromResult<Stream>(new FailingStream()),
        };

        var (error, exit) = await RunCapturingErrorAsync(transport, ["rimport", "host", "/tree"]);

        Assert.Equal("rimport: sendscript: write broke\n", error);
        Assert.Equal("sendscript", exit.Message);
    }

    [Fact]
    public async Task AMountFailureWritesItsMessageAndStatus()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, _, _, _) => Task.FromResult<Stream>(new MemoryStream()),
            Mount = (_, _, _, _) => Task.FromException(new SyscallException("mount broke")),
        };

        var (error, exit) = await RunCapturingErrorAsync(transport, ["rimport", "host", "/tree"]);

        Assert.Equal("rimport host /tree: mount failed: mount broke\n", error);
        Assert.Equal("mount", exit.Message);
    }

    [Fact]
    public async Task ASrvPostFailureWritesItsMessageAndStatus()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        int[] before = DescriptorNumbers(init);
        Process? holder = null;
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, process, _, _) =>
            {
                holder = process;
                return Task.FromResult<Stream>(new TrackingStream());
            },
            Mount = (_, _, _, _) => Task.CompletedTask,
        };

        var (error, exit) = await RunCapturingErrorAsync(transport, ["rimport", "-s", "bad\0name", "host", "/tree"]);

        Assert.StartsWith("rimport: ", error, StringComparison.Ordinal);
        Assert.Equal("srv", exit.Message);
        Assert.NotNull(holder);
        Assert.Contains("kill", await NoteAsync(holder.Pid), StringComparison.Ordinal);
        Assert.Equal(before, DescriptorNumbers(init));
    }

    [Fact]
    public async Task ADialThatGivesDescriptorZeroIsASuccess()
    {
        bool authenticated = false;
        bool mounted = false;
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(0),
            Authenticate = (_, _, _) =>
            {
                authenticated = true;
                return Task.FromResult(new AuthInfo { Secret = [] });
            },
            StartTls = (_, _, _, _, _) => Task.FromResult<Stream>(new TrackingStream()),
            Mount = (_, _, _, _) =>
            {
                mounted = true;
                return Task.CompletedTask;
            },
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.Equal(string.Empty, exit.Message);
        Assert.True(authenticated);
        Assert.True(mounted);
    }

    [Fact]
    public async Task ADialThatReturnsNegativeEndsWithoutAuthOrMount()
    {
        bool authenticated = false;
        bool mounted = false;
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(-1),
            Authenticate = (_, _, _) =>
            {
                authenticated = true;
                return Task.FromResult(new AuthInfo { Secret = [] });
            },
            Mount = (_, _, _, _) =>
            {
                mounted = true;
                return Task.CompletedTask;
            },
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.Equal(string.Empty, exit.Message);
        Assert.False(authenticated);
        Assert.False(mounted);
    }

    [Fact]
    public async Task ATlsThatGivesNoConversationEndsWithoutAMount()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        bool mounted = false;
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, _, _, _) => Task.FromResult<Stream>(null!),
            Mount = (_, _, _, _) =>
            {
                mounted = true;
                return Task.CompletedTask;
            },
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.Equal(string.Empty, exit.Message);
        Assert.False(mounted);
    }

    [Fact]
    public async Task TheSeamsReceiveTheAddressTheKeysTheMountPointAndTheScript()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        string? address = null;
        string? keys = null;
        string? mountPoint = null;
        MountFlags? flags = null;
        var conversation = new TrackingStream();
        var transport = new FakeTransport
        {
            Dial = (_, value) =>
            {
                address = value;
                return Task.FromResult(data);
            },
            Authenticate = (_, _, value) =>
            {
                keys = value;
                return Task.FromResult(new AuthInfo { Secret = [] });
            },
            StartTls = (_, _, _, _, _) => Task.FromResult<Stream>(conversation),
            Mount = (_, _, value, value2) =>
            {
                mountPoint = value;
                flags = value2;
                return Task.CompletedTask;
            },
        };

        await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "-u", "glenda", "-k", "dom=x", "host", "/tree", "/mnt"], transport));

        Assert.Equal("tcp!host!rcpu", address);
        Assert.Equal("proto=p9any role=client user=glenda dom=x", keys);
        Assert.Equal("/mnt", mountPoint);
        Assert.Equal(MountFlags.Replace, flags);
        Assert.True(conversation.Flushed);
        conversation.Position = 0;
        string script = Encoding.UTF8.GetString(conversation.ToArray());
        Assert.EndsWith("\nexec /bin/exportfs -r /tree\n", script, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATimeoutCancelsTheConnection()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = async (_, _, _, _, token) =>
            {
                await Task.Delay(3000, token);
                return new TrackingStream();
            },
        };

        var (error, exit) = await RunCapturingErrorAsync(transport, ["rimport", "-t", "1", "host", "/tree"]);

        Assert.Equal("tls", exit.Message);
        Assert.Contains("tls:", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANullAuthenticationResultEndsWithoutTlsOrMount()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        bool started = false;
        bool mounted = false;
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult<AuthInfo>(null!),
            StartTls = (_, _, _, _, _) =>
            {
                started = true;
                return Task.FromResult<Stream>(new TrackingStream());
            },
            Mount = (_, _, _, _) =>
            {
                mounted = true;
                return Task.CompletedTask;
            },
        };

        ExitException exit = await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.Equal(string.Empty, exit.Message);
        Assert.False(started);
        Assert.False(mounted);
    }

    [Fact]
    public async Task TheHolderCopiesDescriptorsAndNamespaceForTls()
    {
        int data = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        Process? holder = null;
        var transport = new FakeTransport
        {
            Dial = (_, _) => Task.FromResult(data),
            Authenticate = (_, _, _) => Task.FromResult(new AuthInfo { Secret = [] }),
            StartTls = (_, _, process, _, _) =>
            {
                holder = process;
                return Task.FromResult<Stream>(new TrackingStream());
            },
            Mount = (_, _, _, _) => Task.CompletedTask,
        };

        await Assert.ThrowsAsync<ExitException>(
            () => Rimport.MainAsync(init, ["rimport", "host", "/tree"], transport));

        Assert.NotNull(holder);
        VProcess parent = init.Kernel.Table.Get(init.Pid);
        VProcess child = init.Kernel.Table.Get(holder.Pid);
        Assert.NotSame(parent.Descriptors, child.Descriptors);
        Assert.NotSame(parent.ProcessGroup, child.ProcessGroup);
    }

    [Fact]
    public async Task RealTlsReadsThroughTheHolderRatherThanTheParent()
    {
        Process holder = init.ForkProcess(RforkFlags.Proc | RforkFlags.Fdg | RforkFlags.Nameg, child => Task.Delay(System.Threading.Timeout.Infinite));
        (int data, int peer) = await init.PipeAsync();
        await init.WriteAsync(peer, new byte[] { 1, 2, 3 });
        await init.CloseAsync(peer);

        Exception? error = await Record.ExceptionAsync(
            () => new Rimport.RealTransport().StartTlsAsync(init, data, holder, new byte[32], CancellationToken.None));

        IOException io = Assert.IsType<IOException>(error);
        Assert.Equal("fd out of range or not open", io.Message);
    }

    [Fact]
    public async Task TheRealTransportMountsAWorkingConversation()
    {
        string? aname = null;
        var srv = new Srv
        {
            Attach = async r =>
            {
                aname = ((Tattach)r.Ifcall).Aname;
                r.Qid = new Qid(QidType.QTDIR, 0, 0);
                r.Fid!.Qid = r.Qid;
                await r.Srv.RespondAsync(r, null);
            },
        };
        var posted = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        init.Fork(RforkFlags.Proc, async child =>
        {
            Srv.Enter(child);
            posted.SetResult(await srv.PostAsync("rimount"));
        });
        int end = await posted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await init.WaitAsync().WaitAsync(TimeSpan.FromSeconds(2));
        int fd = await init.OpenAsync("/srv/rimount", NinePConstants.ORDWR);
        await init.CloseAsync(end);

        await new Rimport.RealTransport().MountAsync(init, fd, "/n/rimount", MountFlags.Replace | MountFlags.Create);

        Assert.Equal(string.Empty, aname);
        await init.UnmountAsync(null, "/n/rimount");
    }

    [Fact]
    public async Task TheRealTransportRefusesANotOpenDescriptor()
    {
        int fd = await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        await init.CloseAsync(fd);
        var transport = new Rimport.RealTransport();

        await Assert.ThrowsAsync<SyscallException>(() => transport.MountAsync(init, fd, "/n", MountFlags.Replace));
        await Assert.ThrowsAsync<SyscallException>(() => transport.AuthenticateAsync(init, fd, "keys"));
    }

    [Fact]
    public async Task TheRealDialRefusesAnAddressWithNoListener()
    {
        var transport = new Rimport.RealTransport();

        await Assert.ThrowsAsync<SyscallException>(() => transport.DialAsync(init, "tcp!127.0.0.1!1"));
    }

    private static int[] DescriptorNumbers(Process process)
        => process.Kernel.Table.Get(process.Pid).Descriptors.Snapshot().Select(slot => slot.Number).Order().ToArray();

    private async Task AssertClosedAsync(int fd)
        => await Assert.ThrowsAsync<SyscallException>(async () => await init.CloseAsync(fd));

    private async Task<string> NoteAsync(long pid)
    {
        int fd = await init.OpenAsync($"/proc/{pid}/note", NinePConstants.OREAD);
        ReadOnlyMemory<byte> read = await init.ReadAsync(fd, 64);
        await init.CloseAsync(fd);
        return Encoding.UTF8.GetString(read.Span);
    }

    private async Task<(string Error, ExitException Exit)> RunCapturingErrorAsync(FakeTransport transport, params string[] argv)
    {
        int file = await init.CreateAsync("/tmp/err", NinePConstants.OWRITE, 0b110_110_110);
        await init.DupAsync(file, 2);
        await init.CloseAsync(file);

        ExitException exit;
        try
        {
            await Rimport.MainAsync(init, argv, transport);
            throw new Xunit.Sdk.XunitException("rimport did not exit");
        }
        catch (ExitException caught)
        {
            exit = caught;
        }

        int read = await init.OpenAsync("/tmp/err", NinePConstants.OREAD);
        string error = Encoding.UTF8.GetString((await init.ReadAsync(read, 8192)).Span);
        await init.CloseAsync(read);
        return (error, exit);
    }

    private async Task MkdirAsync(string path)
    {
        int fd = await init.CreateAsync(path, NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_111);
        await init.CloseAsync(fd);
    }

    private async Task WriteAsync(string path, string text)
    {
        int fd;
        try
        {
            fd = await init.OpenAsync(path, NinePConstants.OWRITE | NinePConstants.OTRUNC);
        }
        catch (SyscallException)
        {
            fd = await init.CreateAsync(path, NinePConstants.OWRITE, 0b110_110_110);
        }

        await init.WriteAsync(fd, Encoding.UTF8.GetBytes(text));
        await init.CloseAsync(fd);
    }

    private sealed class FakeTransport : Rimport.IRimportTransport
    {
        public Func<Process, string, Task<int>> Dial { get; set; } = (_, _) => throw new InvalidOperationException();

        public Func<Process, int, string, Task<AuthInfo>> Authenticate { get; set; } = (_, _, _) => throw new InvalidOperationException();

        public Func<Process, int, Process, byte[], CancellationToken, Task<Stream>> StartTls { get; set; } = (_, _, _, _, _) => throw new InvalidOperationException();

        public Func<Process, int, string, MountFlags, Task> Mount { get; set; } = (_, _, _, _) => throw new InvalidOperationException();

        public Task<int> DialAsync(Process process, string address) => Dial(process, address);

        public Task<AuthInfo> AuthenticateAsync(Process process, int data, string keys) => Authenticate(process, data, keys);

        public Task<Stream> StartTlsAsync(Process process, int data, Process holder, byte[] secret, CancellationToken cancellationToken)
            => StartTls(process, data, holder, secret, cancellationToken);

        public Task MountAsync(Process process, int fd, string mountPoint, MountFlags flags) => Mount(process, fd, mountPoint, flags);
    }

    private sealed class TrackingStream : MemoryStream
    {
        public bool Flushed { get; private set; }

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            Flushed = true;
            return Task.CompletedTask;
        }
    }

    private sealed class FailingStream : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromException(new IOException("write broke"));
    }
}
