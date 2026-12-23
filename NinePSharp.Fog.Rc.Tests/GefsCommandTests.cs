using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Host;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// gefs as a command of Fog's kernel, run from rc on a booted host: a store reamed in a file of the
// machine's own store, served on /srv and mounted, its console's snapshots, and halt.
public sealed class GefsCommandTests : IAsyncLifetime
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);
    private readonly string directory = Path.Combine(Path.GetTempPath(), $"fog-gefs-{Guid.NewGuid():N}");
    private FogHost host = null!;

    private Process Init => host.Init;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(directory);
        var programs = new Dictionary<string, ProgramMain>(Commands.Commands.All) { ["rc"] = RcProgram.MainAsync, ["gefs"] = GefsCommand.MainAsync };
        host = await FogHost.BootAsync(new FogHostSettings(Path.Combine(directory, "fog.gefs"), "glenda")
        {
            StoreBlocks = 16384,
            Programs = programs,
            Files = new Dictionary<string, string>(StringComparer.Ordinal) { ["rc/lib/rcmain"] = RcProgram.Rcmain },
        }).WaitAsync(Bound);

        // Descriptors 0 to 2 taken, so the pipes the tests make are never among them.
        for (int i = 0; i < 3; i++)
        {
            await Init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        }

        await RcAsync("mkdir -p /tmp /n/a");
    }

    public async Task DisposeAsync()
    {
        foreach (Process p in host.Kernel.Processes.Values.Where(p => p != Init))
        {
            p.PostNote("kill");
        }

        for (int i = 0; i < 200 && host.Kernel.Processes.Count > 1; i++)
        {
            await Task.Delay(50);
        }

        string[] left = [.. host.Kernel.Processes.Values.Where(p => p != Init).Select(p => p.Text)];
        host.Dispose();
        Directory.Delete(directory, recursive: true);
        Assert.True(left.Length == 0, $"processes not ended by kill: {string.Join(' ', left)}");
    }

    [Fact]
    public async Task AStoreIsReamedInAFileItsOwnerAloneMayOpen()
    {
        var r0 = await RcAsync("gefs -r glenda -z 64m -f /tmp/a.gefs");
        Assert.True(r0.Status.Length == 0, r0.Out + r0.Status);
        NinePSharp.Messages.Stat d = await Init.StatAsync("/tmp/a.gefs");
        Assert.Equal((0x20000000u | 0b110_000_000, 67108864UL, "glenda"), (d.Mode, d.Length, d.Uid));
    }

    [Fact]
    public async Task AServedStoreIsMountedWrittenAndKeptAcrossAHalt()
    {
        await RcAsync("gefs -r glenda -z 64m -f /tmp/a.gefs");
        await ServeAsync();
        Assert.Equal(("hello\n", string.Empty), await RcAsync("mount -nc /srv/a /n/a && echo hello >/n/a/f && cat /n/a/f"));
        Assert.Equal("gefs: ending...\n", await ConsoleAsync("halt"));
        await GoneAsync();

        await ServeAsync();
        Assert.Equal(("hello\n", string.Empty), await RcAsync("unmount /n/a; mount -nc /srv/a /n/a && cat /n/a/f"));
    }

    [Fact]
    public async Task TheConsoleForksListsAndDeletesSnapshots()
    {
        await RcAsync("gefs -r glenda -z 64m -f /tmp/a.gefs");
        await ServeAsync();
        await RcAsync("mount -nc /srv/a /n/a && echo one >/n/a/f");
        Assert.Equal("forked: work from main\n", await ConsoleAsync("snap -m main work"));
        Assert.Equal("labeled: kept from main\n", await ConsoleAsync("snap main kept"));
        Assert.Equal("snap: already exists 'kept'\n", await ConsoleAsync("snap main kept"));
        Assert.Equal("snap: open 'nope': does not exist\n", await ConsoleAsync("snap -d nope"));
        Assert.Equal("snap empty\nsnap kept\nsnap main [mutable]\nsnap work [mutable]\n", await ConsoleAsync("snap -l"));

        Assert.Equal(("one\ntwo\none\n", string.Empty), await RcAsync("mkdir -p /n/w && mount -nc /srv/a /n/w work && cat /n/w/f && echo two >/n/w/f && cat /n/w/f /n/a/f"));
        Assert.Equal("snap: snap is mounted: 'work'\n", await ConsoleAsync("snap -d work"));
        await RcAsync("unmount /n/w");
        Assert.Equal("deleted: work\n", await ConsoleAsync("snap -d work"));
        Assert.Equal("deleted: kept\n", await ConsoleAsync("snap -d kept"));
        Assert.Equal("snap empty\nsnap main [mutable]\n", await ConsoleAsync("snap -l"));
        Assert.Equal("synced\n", await ConsoleAsync("sync"));
        Assert.Equal("unknown command 'frob x'\n", await ConsoleAsync("frob x"));
        Assert.Equal("usage: snap -[md] old [new]\n", await ConsoleAsync("snap main"));
    }

    [Fact]
    public async Task SnapshotsAreCommittedListedAndRolledBackThroughFiles()
    {
        await RcAsync("gefs -r glenda -z 64m -f /tmp/a.gefs");
        await ServeAsync();
        Assert.Equal((string.Empty, string.Empty), await RcAsync("mount -nc /srv/a /n/a && mkdir -p /n/s && mount -n /srv/a.snap /n/s"));
        Assert.Equal(("changes\nctl\nlog\n", string.Empty), await RcAsync("ls /n/s/main | sed 's,.*/,,'"));
        Assert.Equal(("a /f\n", string.Empty), await RcAsync("echo one >/n/a/f && cat /n/s/main/changes"));
        Assert.Equal(("1\n", string.Empty), await RcAsync("echo commit >/n/s/main/ctl && cat /n/s/main/log"));
        Assert.Equal((string.Empty, string.Empty), await RcAsync("cat /n/s/main/changes"));
        Assert.Equal(("m /f\na /g\n", string.Empty), await RcAsync("echo two >/n/a/f && echo new >/n/a/g && cat /n/s/main/changes"));

        // Refused while a file of the tree is open, here as the shell's standard input.
        (string refused, string status) = await RcAsync("echo rollback 1 >/n/s/main/ctl </n/a/g");
        Assert.Contains("rollback -- files are open", refused, StringComparison.Ordinal);
        Assert.NotEqual(string.Empty, status);

        // The tree as it was is committed first, as 2, so the rollback is undone by rolling back to it.
        Assert.Equal(("one\n1\n2\n", string.Empty), await RcAsync("echo rollback 1 >/n/s/main/ctl && cat /n/a/f /n/s/main/log"));
        Assert.Equal((string.Empty, string.Empty), await RcAsync("test ! -e /n/a/g"));
        Assert.Equal(("two\nnew\n", string.Empty), await RcAsync("echo rollback 2 >/n/s/main/ctl && cat /n/a/f /n/a/g"));

        // That rollback is undoable too: the tree it left, as commit 1 had it, is 3.
        Assert.Equal(("1\n2\n3\nkept\n", string.Empty), await RcAsync("echo commit kept >/n/s/main/ctl && cat /n/s/main/log"));
        Assert.Equal(("1\n3\nkept\n", string.Empty), await RcAsync("echo drop 2 >/n/s/main/ctl && cat /n/s/main/log"));
        foreach ((string line, string error) in (List<(string, string)>)[
            ("commit kept", "commit 'kept' exists"),
            ("commit .hidden", "bad commit name '.hidden'"),
            ("rollback nope", "no commit 'nope'"),
            ("drop nope", "no commit 'nope'"),
            ("frob", "usage: commit [name] | rollback name | drop name")])
        {
            Assert.Contains(error, (await RcAsync($"echo {line} >/n/s/main/ctl")).Out, StringComparison.Ordinal);
        }

        // A tree forked on the console is a directory of its own.
        Assert.Equal("forked: work from main\n", await ConsoleAsync("snap -m main work"));
        Assert.Equal(("main\nwork\n", string.Empty), await RcAsync("ls /n/s | sed 's,.*/,,'"));
        Assert.Equal((string.Empty, string.Empty), await RcAsync("cat /n/s/work/log"));
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("tests-pass", true)]
    [InlineData("v1.2_rc", true)]
    [InlineData("", false)]
    [InlineData(".hidden", false)]
    [InlineData("a/b", false)]
    [InlineData("a@b", false)]
    [InlineData("a b", false)]
    public void ACommitNameIsAPlainToken(string name, bool plain) => Assert.Equal(plain, SnapFiles.IsName(name));

    [Fact]
    public async Task AStoreIsServedOnEachAddressAnnounced()
    {
        await RcAsync("gefs -r glenda -z 64m -f /tmp/a.gefs");
        Assert.Equal((string.Empty, string.Empty), await RcAsync("gefs -A -n a -a tcp!127.0.0.1!17565 -f /tmp/a.gefs </dev/null >/dev/null >[2]/dev/null"));
        await RcAsync("mount -nc /srv/a /n/a && echo near >/n/a/f");
        for (int i = 0; i < 100; i++)
        {
            (string read, string status) = await RcAsync("mkdir -p /n/b && srv -n tcp!127.0.0.1!17565 b /n/b >[2=1] && cat /n/b/f");
            if (status.Length == 0)
            {
                Assert.Equal("near\n", read);
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("the announced address never answered");
    }

    [Fact]
    public async Task WhileServedNoOtherProcessOpensTheFile()
    {
        await RcAsync("gefs -r glenda -z 64m -f /tmp/a.gefs");
        await ServeAsync();
        (string output, string status) = await RcAsync("gefs -n b -f /tmp/a.gefs");
        Assert.StartsWith("gefs: open /tmp/a.gefs: ", output, StringComparison.Ordinal);
        Assert.NotEqual(string.Empty, status);
    }

    [Theory]
    [InlineData("gefs", "usage: gefs [-As] [-r user] [-z size] [-n srv] [-a net]... -f dev\n")]
    [InlineData("gefs -x -f /tmp/a.gefs", "usage: gefs [-As] [-r user] [-z size] [-n srv] [-a net]... -f dev\n")]
    [InlineData("gefs -f /tmp/a.gefs extra", "usage: gefs [-As] [-r user] [-z size] [-n srv] [-a net]... -f dev\n")]
    [InlineData("gefs -r glenda -z 12q -f /tmp/a.gefs", "gefs: bad size\n")]
    [InlineData("gefs -r glenda -z 16k -f /tmp/a.gefs", "gefs: bad size\n")]
    [InlineData("gefs -f /tmp/none.gefs", "gefs: open /tmp/none.gefs: ")]
    public async Task ARefusedRunSaysWhy(string command, string said)
    {
        (string output, string status) = await RcAsync(command);
        Assert.StartsWith(said, output, StringComparison.Ordinal);
        Assert.NotEqual(string.Empty, status);
    }

    [Theory]
    [InlineData("1048576", 1L << 20)]
    [InlineData("1024k", 1L << 20)]
    [InlineData("64m", 64L << 20)]
    [InlineData("2G", 2L << 30)]
    [InlineData("1048577", 1L << 20)]
    [InlineData("0", null)]
    [InlineData("m", null)]
    [InlineData("1t", null)]
    [InlineData("-1m", null)]
    [InlineData("1023k", null)]
    [InlineData("99999999999g", null)]
    public void ASizeIsWholeBlocksOfAtLeastAMebibyte(string text, long? size) => Assert.Equal(size, GefsCommand.Size(text));

    private async Task ServeAsync()
    {
        Assert.Equal((string.Empty, string.Empty), await RcAsync("gefs -A -n a -f /tmp/a.gefs </dev/null >/dev/null >[2]/dev/null"));
    }

    // Until the halted server has let its posts go.
    private async Task GoneAsync()
    {
        for (int i = 0; i < 200; i++)
        {
            if ((await RcAsync("ls /srv")).Out.Split('\n').All(l => l != "/srv/a"))
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("/srv/a is still posted");
    }

    // A console command, written to /srv/a.cmd after its prompt, and its answer.
    private async Task<string> ConsoleAsync(string command)
    {
        int fd = await Init.OpenAsync("/srv/a.cmd", NinePConstants.ORDWR);
        try
        {
            Assert.Equal("gefs# ", await ReadAsync(fd));
            await Init.WriteAsync(fd, Encoding.UTF8.GetBytes(command + "\n"));
            return await ReadAsync(fd);
        }
        finally
        {
            await Init.CloseAsync(fd);
        }
    }

    private async Task<string> ReadAsync(int fd) => Encoding.UTF8.GetString((await Init.ReadAsync(fd, 8192).AsTask().WaitAsync(Bound)).Span);

    // rc -c, its standard output and error together, and its exit status.
    private async Task<(string Out, string Status)> RcAsync(string script)
    {
        (int outr, int outw) = await Init.PipeAsync();
        long pid = Init.Fork(RforkFlags.Proc | RforkFlags.Fdg, async child =>
        {
            await child.DupAsync(await child.OpenAsync("/dev/null", NinePConstants.OREAD), 0);
            await child.DupAsync(outw, 1);
            await child.DupAsync(outw, 2);
            await child.CloseAsync(outr);
            await child.CloseAsync(outw);
            await child.ExecAsync("/bin/rc", ["rc", "-c", script]);
        });
        await Init.CloseAsync(outw);
        var bytes = new List<byte>();
        for (ReadOnlyMemory<byte> b; !(b = await Init.ReadAsync(outr, 8192).AsTask().WaitAsync(Bound)).IsEmpty;)
        {
            bytes.AddRange(b.Span);
        }

        await Init.CloseAsync(outr);
        Waitmsg w;
        do
        {
            w = await Init.WaitAsync().WaitAsync(Bound);
        }
        while (w.Pid != pid);
        return (Encoding.UTF8.GetString([.. bytes]), w.Message);
    }
}
