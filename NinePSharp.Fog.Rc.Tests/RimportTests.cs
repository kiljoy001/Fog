using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Rc;
using NinePSharp.Fog.Rc.Tests.Support;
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
}
