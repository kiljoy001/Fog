using System.Globalization;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Dis;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Rc;
using NinePSharp.Namespaces;
using Reqnroll;
using Xunit;

namespace NinePSharp.Fog.Dis.Tests.Steps;

// Dis.feature, slice 1: exec, init and status.
[Binding]
public sealed class DisExecSteps
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);
    private Process init = null!;
    private Waitmsg? waited;
    private long child;
    private string? failure;
    private string? childName;
    private string? childFile;
    private bool childBound;
    private string piped = string.Empty;

    [Given("a kernel that runs Dis modules")]
    public async Task GivenAKernel()
    {
        var programs = new Dictionary<string, ProgramMain> { ["rc"] = RcProgram.MainAsync };
        FogKernel kernel = FogKernel.InMemory(programs, "glenda", loaders: new DisLoader().LoadAsync);
        init = await kernel.BootAsync();
        await init.CloseAsync(await init.CreateAsync("/root/rc/lib", NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_101));
        await WriteAsync("/root/rc/lib/rcmain", Encoding.UTF8.GetBytes(RcProgram.Rcmain));
    }

    [Given(@"^a module whose first bytes are (c0 0c 80 30|c0 0e 17 22) installed at (\S+)$")]
    public Task GivenModule(string bytes, string path)
    {
        byte[] image = Fixture("args.dis");
        if (bytes == "c0 0e 17 22")
        {
            // A signed module: SMAGIC, the signature's length and bytes, then the rest of the header.
            image = [0xc0, 0x0e, 0x17, 0x22, 0x04, .. "sig!"u8, .. image.AsSpan(4)];
        }

        Assert.Equal(bytes, string.Join(' ', image[..4].Select(b => b.ToString("x2", CultureInfo.InvariantCulture))));
        return WriteAsync(path, image);
    }

    [Given(@"^a file at (\S+) that starts with c0 0c 80 30 and is truncated after its header$")]
    public Task GivenTruncated(string path) => WriteAsync(path, Fixture("args.dis")[..12]);

    [Given(@"^a file at (\S+) that is a module with no init$")]
    public Task GivenNoInit(string path) => WriteAsync(path, Fixture("noinit.dis"));

    [Given(@"^purgatorio's echo\.dis and cat\.dis installed at /bin/echo and /bin/cat$")]
    public async Task GivenEchoAndCat()
    {
        await WriteAsync("/bin/echo", Fixture("echo.dis"));
        await WriteAsync("/bin/cat", Fixture("cat.dis"));
    }

    [Given(@"^a Dis command whose init (returns|raises ""fail:usage""|raises ""array bounds error"")$")]
    public async Task GivenStatusCommand(string ends)
    {
        await WriteAsync("/bin/status", Fixture("status.dis"));
        string how = ends switch
        {
            "returns" => "ok",
            "raises \"fail:usage\"" => "fail",
            _ => "bounds",
        };
        child = init.Fork(RforkFlags.Fdg, process => process.ExecAsync("/bin/status", ["status", how]));
    }

    [Given(@"^""(.*)"" holds ""(.*)"" and sysedge\.dis is installed at (\S+)$")]
    public async Task GivenSysEdge(string file, string contents, string path)
    {
        await WriteAsync(file, Encoding.UTF8.GetBytes(contents));
        await WriteAsync(path, Fixture("sysedge.dis"));
    }

    [Given(@"^spawn\.dis installed at (\S+), whose init returns before the Prog it spawned prints$")]
    public Task GivenSpawn(string path) => WriteAsync(path, Fixture("spawn.dis"));

    [Given(@"^natives\.dis installed at (\S+)$")]
    public Task GivenNatives(string path) => WriteAsync(path, Fixture("natives.dis"));

    [When(@"^a process execs (\S+) with argv ""(.*)""$")]
    public Task WhenExec(string path, string argv) => PipedAsync(path, argv.Split(' '));

    [When(@"^a process with ""(.*)"" open as descriptor 3 and /tmp bound on /usr execs (\S+)$")]
    public async Task WhenFailingExec(string file, string path)
    {
        await WriteAsync(file, "d"u8.ToArray());
        child = init.Fork(RforkFlags.Fdg | RforkFlags.Nameg, async process =>
        {
            await process.DupAsync(await process.OpenAsync(file, NinePConstants.OREAD), 3);
            await process.BindAsync("/tmp", "/usr", MountFlags.Replace);
            try
            {
                await process.ExecAsync(path, [path]);
            }
            catch (SyscallException error)
            {
                failure = error.Message;
                childFile = Encoding.UTF8.GetString((await process.PReadAsync(3, 1, 0)).Span);
                childBound = (await process.StatAsync("/usr/f")).Name == "f";
                childName = process.Text;
                process.Exits(error.Message);
            }
        });
        waited = await init.WaitAsync().WaitAsync(Bound);
    }

    [When(@"^rc runs ""(.*)""$")]
    public Task WhenRc(string script) => PipedAsync("/bin/rc", ["rc", "-c", script]);

    [When("its parent waits for it")]
    public async Task WhenWaits() => waited = await init.WaitAsync().WaitAsync(Bound);

    [Then(@"^exec loads it as Dis and calls its init with argv ""(.*)""$")]
    public void ThenInitRan(string argv)
    {
        Assert.Equal(argv + "\n", piped); // and ctxt was nil
        Assert.Equal(string.Empty, waited!.Message);
    }

    [Then(@"^exec fails with ""(.*)""$")]
    public void ThenExecFails(string message) => Assert.Equal(message, failure);

    [Then(@"^the process still has descriptor 3 open, /tmp bound on /usr and its own name$")]
    public void ThenUnchanged()
    {
        Assert.Equal("d", childFile);
        Assert.True(childBound);
        Assert.Equal("*init*", childName);
    }

    [Then(@"^rc's standard output is ""(.*)""$")]
    public void ThenRcOutput(string output)
    {
        Assert.Equal(output.Replace("\\n", "\n", StringComparison.Ordinal), piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    // <no such file>, <empty path> and <bad fd> are the kernel's texts for opening a missing file,
    // for opening "" (a nil Limbo string, as string2c makes it) and for a descriptor that is not
    // open, asked of the kernel itself.
    [Then("it prints, with the kernel's own error texts")]
    public async Task ThenPrints(string expected)
    {
        string missing = (await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync("/does/not/exist", NinePConstants.OREAD))).Message;
        string empty = (await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync(string.Empty, NinePConstants.OREAD))).Message;
        string badFd = (await Assert.ThrowsAsync<SyscallException>(async () => await init.DupAsync(99, -1))).Message;
        Assert.NotEqual(missing, empty);
        Assert.Equal(
            expected.Replace("<no such file>", missing, StringComparison.Ordinal).Replace("<empty path>", empty, StringComparison.Ordinal).Replace("<bad fd>", badFd, StringComparison.Ordinal),
            piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    [Then(@"^the Waitmsg status is ""(.*)""$")]
    public void ThenStatus(string status)
    {
        Assert.Equal(child, waited!.Pid);
        Assert.Equal(status.Length == 0 ? string.Empty : $"status {child}: {status}", waited.Message);
    }

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private async Task PipedAsync(string path, string[] argv)
    {
        var (first, second) = await init.PipeAsync();
        child = init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(first, 1);
            foreach (int end in new[] { first, second }.Where(end => end != 1))
            {
                await process.CloseAsync(end);
            }

            await process.ExecAsync(path, argv);
        });
        await init.CloseAsync(first);
        var output = new StringBuilder();
        Task<Waitmsg> wait = init.WaitAsync().WaitAsync(Bound);
        for (ReadOnlyMemory<byte> block; !(block = await init.ReadAsync(second, 8192).AsTask().WaitAsync(Bound)).IsEmpty;)
        {
            output.Append(Encoding.UTF8.GetString(block.Span));
        }

        await init.CloseAsync(second);
        waited = await wait;
        piped = output.ToString();
    }

    private async Task WriteAsync(string path, byte[] contents)
    {
        int fd = await init.CreateAsync(path, NinePConstants.OWRITE, 0b111_111_101);
        await init.WriteAsync(fd, contents);
        await init.CloseAsync(fd);
    }
}
