using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NinePSharp.Constants;
using NinePSharp.Fog.Dis;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Kernel.Tests.Support;
using NinePSharp.Fog.Rc;
using NinePSharp.Namespaces;
using NinePSharp.Server.FileSystem;
using Reqnroll;
using Xunit;

namespace NinePSharp.Fog.Dis.Tests.Steps;

// Dis.feature, slices 1 and 2: exec, init and status, then the file, descriptor and namespace Sys
// calls on the process's environment.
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
    private string bits = "64";
    private string? hostPath;
    private bool closed;
    private string flag = string.Empty;
    private bool standard;
    private string[] procs = [];
    private FileServerHarness? server;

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

    [Given(@"^""(\S+)"" holds ""(.*)""$")]
    public Task GivenHolds(string file, string contents) => WriteAsync(file, Encoding.UTF8.GetBytes(contents));

    [Given(@"^spawn\.dis installed at (\S+), whose init returns before the Prog it spawned prints$")]
    public Task GivenSpawn(string path) => WriteAsync(path, Fixture("spawn.dis"));

    [Given(@"^natives\.dis installed at (\S+)$")]
    public Task GivenNatives(string path) => WriteAsync(path, Fixture("natives.dis"));

    [Given(@"^the (32|64)-bit fixture ""(\S+\.b)"" installed at (\S+)$")]
    public Task GivenFixture(string bitness, string name, string path)
    {
        bits = bitness;
        string image = $"{Path.GetFileNameWithoutExtension(name)}.{bitness}.dis";
        return WriteAsync(path, Fixture(image));
    }

    // FOG_DIS_08: sysspawn binds /tmp/sp/a over /tmp/sp/b, then spawns; each Prog dups a file it
    // opens to a number of its own and the other looks for it.
    [When("^a Prog binds /a over /b and then spawns a Prog$")]
    public Task WhenSpawned() => PipedAsync("/bin/sysspawn", ["sysspawn"]);

    [Then("^the spawned Prog sees /a at /b$")]
    public void ThenSpawnedSees()
    {
        Assert.Contains("child sees the bind 1\n", piped, StringComparison.Ordinal);
        Assert.Equal(string.Empty, waited!.Message);
    }

    [Then("^a descriptor either Prog opens afterwards is visible to the other$")]
    public void ThenDescriptorsShared()
    {
        Assert.Contains("child holds the parent's 1\n", piped, StringComparison.Ordinal);
        Assert.Contains("parent holds the child's 1\n", piped, StringComparison.Ordinal);
    }

    // FOG_DIS_09: syspctl, given the flag, spawns its sibling before the pctl.
    [Given(@"^a Prog that spawned a sibling before calling pctl\((\w+), nil\)$")]
    public void GivenSibling(string name) => flag = name;

    // The Prog binds, opens or sets in the group the flag gave it; the sibling reports what it sees.
    [When(@"^the Prog changes its (namespace|descriptors|environment)$")]
    public Task WhenChanges(string group) => PipedAsync("/bin/syspctl", ["syspctl", flag]);

    [Then(@"^the sibling's (namespace|descriptors|environment) is unchanged$")]
    public void ThenSiblingUnchanged(string group)
    {
        string expected = group switch
        {
            "namespace" => "prog sees marker 1\nsibling sees marker 0\n",
            "descriptors" => "prog opened 1\nsibling holds it 0\n",
            _ => "prog set pvar 1\nsibling has pvar 0\n",
        };
        Assert.Equal(expected, piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    // The process's other Fog process, init, which shares its namespace and environment groups:
    // no bind on /tmp/pc/b, no pvar, and no descriptor 20.
    [Then("^other Fog processes see no change$")]
    public async Task ThenOthersUnchanged()
    {
        await Assert.ThrowsAsync<SyscallException>(async () => await init.StatAsync("/tmp/pc/b/marker"));
        await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync("/env/pvar", NinePConstants.OREAD));
        await Assert.ThrowsAsync<SyscallException>(async () => await init.DupAsync(20, -1));
    }

    // FOG_DIS_10: sysnewfd dups a file to 5, run with /dev/null as 0 and 2 and its output as 1.
    [Given("^a Prog holding descriptors 0, 1, 2 and 5$")]
    public void GivenHolding() => standard = true;

    [When(@"^it calls pctl\(NEWFD, 1 :: 5 :: nil\)$")]
    public Task WhenNewFd() => PipedAsync("/bin/sysnewfd", ["sysnewfd"], standard);

    [Then("^it holds descriptors 1 and 5 only$")]
    public void ThenHolds()
    {
        Assert.Equal("before 0 1 2 5\nafter 1 5\n", piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    // FOG_DIS_11: sysprogs says the ids its four Progs' pctl gives, then waits; /proc is read
    // while it does, and it is killed.
    [When("^a Dis program spawns three Progs$")]
    public Task WhenThreeProgs() => NotedAsync(
        "/bin/sysprogs",
        said => said.Count(c => c == '\n') == 4,
        async process =>
        {
            int fd = await init.OpenAsync("/proc", NinePConstants.OREAD);
            var entries = new List<string>();
            for (IReadOnlyList<NinePSharp.Messages.Stat> block; (block = await init.DirReadAsync(fd)).Count > 0;)
            {
                entries.AddRange(block.Select(entry => entry.Name));
            }

            await init.CloseAsync(fd);
            var table = new List<string>();
            foreach (string pid in entries.Where(name => name.All(char.IsAsciiDigit)))
            {
                try
                {
                    table.Add($"{pid} {(await ReadAsync($"/proc/{pid}/status")).Split(' ', 2)[0]}");
                }
                catch (SyscallException)
                {
                    // Gone between the listing and the read.
                }
            }

            procs = [.. table];
            process.Kill();
        });

    [Then("^Fog's process table holds one process for the program$")]
    public void ThenOneProcess()
        => Assert.Equal([child.ToString(System.Globalization.CultureInfo.InvariantCulture)], procs.Where(entry => entry.EndsWith(" sysprogs", StringComparison.Ordinal)).Select(entry => entry.Split(' ')[0]));

    [Then("^each pctl returns a distinct id that no Fog process holds$")]
    public void ThenDistinctIds()
    {
        string[] ids = piped.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, ids.Distinct().Count());
        Assert.Empty(ids.Intersect(procs.Select(entry => entry.Split(' ')[0])));
        Assert.All(ids, id => Assert.True(long.Parse(id, System.Globalization.CultureInfo.InvariantCulture) > 0, id));
    }

    // FOG_DIS_12: greet installed at /tmp/gsrc/greet.dis and an empty /dis/lib; sysloadprog's
    // first Prog forks its namespace and binds the one over the other.
    [Given("^a library module bound at /dis/lib/greet.dis in one Prog's namespace only$")]
    public async Task GivenPrivateLibrary()
    {
        foreach (string dir in (string[])["/tmp/gsrc", "/dis", "/dis/lib"])
        {
            try
            {
                await init.CloseAsync(await init.CreateAsync(dir, NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_101));
            }
            catch (SyscallException)
            {
                // There already.
            }
        }

        await WriteAsync("/tmp/gsrc/greet.dis", Fixture($"greet.{bits}.dis"));
    }

    [When("^that Prog loads /dis/lib/greet.dis$")]
    public Task WhenProgLoads() => PipedAsync("/bin/sysloadprog", ["sysloadprog"]);

    [Then("^the load succeeds$")]
    public void ThenLoaded() => Assert.StartsWith("bound hello from greet\n", piped, StringComparison.Ordinal);

    [Then("^the same load in a Prog without that binding returns nil$")]
    public async Task ThenSiblingNil()
    {
        string missing = (await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync("/dis/lib/greet.dis", NinePConstants.OREAD))).Message;
        Assert.Equal($"bound hello from greet\nsibling nil: {Inferno(missing)}\n", piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    // FOG_DIS_13: sysfdgc drops its only FD, then sleeps, which the VM collects before.
    [When("^a Dis program opens a file and drops every reference to its FD$")]
    public Task WhenDropsFd() => PipedAsync("/bin/sysfdgc", ["sysfdgc"]);

    [Then("^after the VM collects it the kernel no longer holds that descriptor$")]
    public void ThenFdClosed()
    {
        Assert.Equal("open 1\nclosed 1\n", piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    // FOG_DIS_38: sysnet, given a free port to announce, one that nothing announces and one to
    // dial from.
    [When("^a Dis program announces a TCP address, a Prog listens on it, and another Prog dials it$")]
    public Task WhenNetworked()
        => PipedAsync("/bin/sysnet", ["sysnet", .. Enumerable.Range(0, 3).Select(_ => InfernoTreeTests.FreePort().ToString(System.Globalization.CultureInfo.InvariantCulture))]);

    [Then("^each Connection holds the descriptors and directory Inferno's does$")]
    public void ThenConnections()
    {
        Assert.StartsWith("announce 0 ctl 1 data 0 dir 1\ndial 0 ctl 1 data 1 dir 1\nlisten 0 ctl 1 data 0 dir 1\n", piped, StringComparison.Ordinal);
        Assert.Equal(string.Empty, waited!.Message);
    }

    [Then("^the listening Prog accepts the call and the dialer reads back what it wrote$")]
    public void ThenEchoed() => Assert.Contains("\ndialer read echo hello\n", piped, StringComparison.Ordinal);

    [Then("^a dial from a local port reaches the listener from that port$")]
    public void ThenFromLocal() => Assert.Contains("\nlocal dial 0\nremote from local 1\n", piped, StringComparison.Ordinal);

    [Then("^a dial nothing answers fails with nil descriptors$")]
    public void ThenRefused() => Assert.EndsWith("\nrefused -1 ctl 0 data 0\n", piped, StringComparison.Ordinal);

    // FOG_DIS_14: syskill's reader Prog parks on a pipe whose writer it holds itself, in a
    // descriptor group of its own, and its first Prog loops once it has said "ready".
    [Given(@"^a (\d+)-bit Dis program with one Prog parked on a pipe read and one Prog in a loop$")]
    public Task GivenKillable(string bitness) => GivenFixture(bitness, "syskill.b", "/bin/syskill");

    // Killed once it has said "ready", and read on until every copy of its output closes.
    [When("^the Fog process is killed$")]
    public Task WhenKilled() => NotedAsync("/bin/syskill", said => said == "ready\n", process =>
    {
        process.Kill();
        return Task.CompletedTask;
    });

    // FOG_DIS_37: the note written to its /proc note file, as rc's kill writes one, once it has
    // said "ready".
    [When(@"^the note ""(\w+)"" is written to the Fog process's /proc note file$")]
    public Task WhenNoted(string note) => NotedAsync("/bin/syskill", said => said == "ready\n", async process =>
    {
        int fd = await init.OpenAsync($"/proc/{process.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture)}/note", NinePConstants.OWRITE);
        await init.WriteAsync(fd, Encoding.UTF8.GetBytes(note));
        await init.CloseAsync(fd);
    });

    [Then(@"^both Progs end, the parent's Waitmsg reports ""(\w+)""$")]
    public void ThenNoted(string note)
    {
        Assert.Equal("ready\n", piped);
        Assert.Equal(child, waited!.Pid);
        Assert.EndsWith($": {note}", waited.Message, StringComparison.Ordinal);
    }

    [Then("^both Progs end, the parent's Waitmsg reports the kill$")]
    public void ThenKilled()
    {
        Assert.Equal("ready\n", piped);
        Assert.Equal(child, waited!.Pid);
        Assert.EndsWith(": kill", waited.Message, StringComparison.Ordinal);
    }

    // The output's end came: no Prog's descriptor group, the process's or the reader's own,
    // holds the pipe's writer.
    [Then("^no descriptor of the program stays open$")]
    public void ThenNothingOpen() => Assert.True(closed);

    [Given(@"^""(\S+)"" holds ""(.*)"" with mode 8r([0-7]+)$")]
    public async Task GivenFileWithMode(string path, string contents, string mode)
    {
        int fd = await init.CreateAsync(path, NinePConstants.OWRITE, Convert.ToUInt32(mode, 8));
        await init.WriteAsync(fd, Encoding.UTF8.GetBytes(contents));
        await init.CloseAsync(fd);
    }

    [Given(@"^a 9P file server whose tree holds ""(\S+)"" with ""(.*)""$")]
    public void GivenServer(string file, string contents)
    {
        server = new FileServerHarness();
        server.Root.AddChild(new NinePFile(file, Encoding.UTF8.GetBytes(contents)));
    }

    [Given(@"^the server's tree holds ""(\S+)"" with ""(.*)""$")]
    public void GivenServerFile(string file, string contents) => server!.Root.AddChild(new NinePFile(file, Encoding.UTF8.GetBytes(contents)));

    [Given(@"^the server reads at most (\d+) bytes and refuses its second read of ""(\S+)""$")]
    public void GivenShortReads(int limit, string file)
    {
        server!.ReadLimit = limit;
        server.FileReadRefusal = (file, "server read error");
        server.ReadsBeforeRefusal = 1;
    }

    [Given(@"^the server gives opens an iounit of (\d+)$")]
    public void GivenIoUnit(uint iounit) => server!.IoUnit = iounit;

    [Given("^the server authenticates$")]
    public void GivenAuthenticates() => server!.Authenticates = true;

    [Given(@"^the process has the client end of a 9P connection as descriptor (\d+)$")]
    public async Task GivenConnection(int fd)
    {
        var (client, end) = await init.PipeAsync();
        if (client != fd)
        {
            await init.DupAsync(client, fd);
            await init.CloseAsync(client);
        }

        server!.Serve(init, end);
    }

    [When(@"^a process execs (\S+) with argv ""(.*)""$")]
    public Task WhenExec(string path, string argv) => PipedAsync(path, argv.Split(' '));

    // FOG_DIS_35: the last argument is where greet's fixture lies on the silo host's own disk, a
    // file the process's namespace does not hold.
    [When(@"^a process execs (\S+) with argv ""(.*)"" and the host path of the greet fixture$")]
    public Task WhenExecWithHostPath(string path, string argv)
    {
        hostPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", $"greet.{bits}.dis");
        Assert.True(File.Exists(hostPath));
        return PipedAsync(path, [.. argv.Split(' '), hostPath]);
    }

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

    [When("^a Dis program opens /does/not/exist$")]
    public Task WhenOpenMissing() => PipedAsync("/bin/syserror", ["syserror"]);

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
        Assert.Equal(Unescape(output), piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    [Then(@"^it prints ""(.*)""$")]
    public void ThenPrintsExactly(string output)
    {
        Assert.Equal(Unescape(output), piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    // <no such file>, <empty path> and <bad fd> are the kernel's texts for opening a missing file,
    // for opening "" (a nil Limbo string, as string2c makes it) and for a descriptor that is not
    // open, asked of the kernel itself. <no such host file> is its text for opening the host path
    // FOG_DIS_35 passes, which names whichever of the path's elements the namespace lacks first.
    [Then("it prints, with the kernel's own error texts")]
    public async Task ThenPrints(string expected)
    {
        string missing = (await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync("/does/not/exist", NinePConstants.OREAD))).Message;
        string empty = (await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync(string.Empty, NinePConstants.OREAD))).Message;
        string badFd = (await Assert.ThrowsAsync<SyscallException>(async () => await init.DupAsync(99, -1))).Message;
        Assert.NotEqual(missing, empty);
        if (hostPath is not null)
        {
            string host = (await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync(hostPath, NinePConstants.OREAD))).Message;
            Assert.StartsWith("file does not exist", host, StringComparison.Ordinal);
            expected = expected.Replace("<no such host file>", Inferno(host), StringComparison.Ordinal);
        }

        Assert.Equal(
            expected.Replace("<no such file>", Inferno(missing), StringComparison.Ordinal).Replace("<empty path>", Inferno(empty), StringComparison.Ordinal).Replace("<bad fd>", Inferno(badFd), StringComparison.Ordinal),
            piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    [Then(@"^sprint\(""%r""\) gives the kernel's error text for that open$")]
    public async Task ThenErrorText()
    {
        string missing = (await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync("/does/not/exist", NinePConstants.OREAD))).Message;
        Assert.Equal(Inferno(missing) + "\n", piped);
        Assert.Equal(string.Empty, waited!.Message);
    }

    [Then(@"^a Fog command in the same namespace reads ""(.*)"" from (\S+)$")]
    public async Task ThenCommandReads(string contents, string path)
    {
        int fd = await init.OpenAsync(path, NinePConstants.OREAD);
        var read = await init.ReadAsync(fd, 8192);
        await init.CloseAsync(fd);
        Assert.Equal(contents, Encoding.UTF8.GetString(read.Span));
    }

    [Then(@"^""(\S+)"" holds ""(.*)""$")]
    public async Task ThenFileHolds(string path, string contents)
    {
        int fd = await init.OpenAsync(path, NinePConstants.OREAD);
        var read = await init.ReadAsync(fd, 8192);
        await init.CloseAsync(fd);
        Assert.Equal(contents, Encoding.UTF8.GetString(read.Span));
    }

    [Then(@"^the server was asked to authenticate ""(.*)"" for ""(.*)""$")]
    public void ThenAskedToAuthenticate(string user, string aname) => Assert.Equal([(user, aname)], server!.Auths);

    [Then(@"^the server was asked to attach ""(.*)"" for ""(.*)""$")]
    public void ThenAskedToAttach(string user, string aname) => Assert.Equal([(user, aname)], server!.Attaches);

    [Then(@"^the Waitmsg status is ""(.*)""$")]
    public void ThenStatus(string status)
    {
        Assert.Equal(child, waited!.Pid);
        Assert.Equal(status.Length == 0 ? string.Empty : $"status {child}: {status}", waited.Message);
    }

    [AfterScenario]
    public async Task AfterScenario()
    {
        if (server is not null)
        {
            await server.DisposeAsync();
        }
    }

    // The kernel's text as a Dis program is given it: 9front's "error: 'name'" as Inferno's
    // "'name' error", and any other text as it is.
    private static string Inferno(string kernel)
        => Regex.Match(kernel, "^(?<error>.*): (?<name>'.*')$", RegexOptions.Singleline) is { Success: true } named
            ? $"{named.Groups["name"].Value} {named.Groups["error"].Value}"
            : kernel;

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static string Unescape(string text) => text.Replace("\\n", "\n", StringComparison.Ordinal);

    // The program run with its output on a pipe, and once what it has said is ready, the note
    // given; then read on until every copy of its output closes.
    private async Task NotedAsync(string path, Func<string, bool> ready, Func<Process, Task> note)
    {
        var (first, second) = await init.PipeAsync();
        var started = new TaskCompletionSource<Process>(TaskCreationOptions.RunContinuationsAsynchronously);
        child = init.Fork(RforkFlags.Fdg, async process =>
        {
            started.SetResult(process);
            await process.DupAsync(first, 1);
            foreach (int end in new[] { first, second }.Where(end => end != 1))
            {
                await process.CloseAsync(end);
            }

            await process.ExecAsync(path, [Path.GetFileName(path)]);
        });
        await init.CloseAsync(first);
        var output = new StringBuilder();
        for (ReadOnlyMemory<byte> block; !(block = await init.ReadAsync(second, 8192).AsTask().WaitAsync(Bound)).IsEmpty;)
        {
            output.Append(Encoding.UTF8.GetString(block.Span));
            if (ready(output.ToString()))
            {
                await note(await started.Task);
            }
        }

        closed = true;
        await init.CloseAsync(second);
        piped = output.ToString();
        waited = await init.WaitAsync().WaitAsync(Bound);
    }

    // With standard, /dev/null is the program's descriptors 0 and 2 beside its output on 1.
    private async Task PipedAsync(string path, string[] argv, bool standard = false)
    {
        var (first, second) = await init.PipeAsync();
        child = init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(first, 1);
            foreach (int end in new[] { first, second }.Where(end => end != 1))
            {
                await process.CloseAsync(end);
            }

            if (standard)
            {
                int none = await process.OpenAsync("/dev/null", NinePConstants.ORDWR);
                foreach (int fd in new[] { 0, 2 }.Where(fd => fd != none))
                {
                    await process.DupAsync(none, fd);
                }

                if (none is not 0 and not 2)
                {
                    await process.CloseAsync(none);
                }
            }

            await process.ExecAsync(path, argv);
        });
        await init.CloseAsync(first);
        var output = new StringBuilder();
        Task<Waitmsg> wait = init.WaitAsync().WaitAsync(Bound);
        try
        {
            for (ReadOnlyMemory<byte> block; !(block = await init.ReadAsync(second, 8192).AsTask().WaitAsync(Bound)).IsEmpty;)
            {
                output.Append(Encoding.UTF8.GetString(block.Span));
            }
        }
        catch (TimeoutException)
        {
            // What it said before it stopped, for the failure to show.
            throw new TimeoutException($"{string.Join(' ', argv)} said, before it stopped (exit seen: {wait.IsCompletedSuccessfully}):\n{output}");
        }

        await init.CloseAsync(second);
        waited = await wait;
        piped = output.ToString();
    }

    private async Task<string> ReadAsync(string path)
    {
        int fd = await init.OpenAsync(path, NinePConstants.OREAD);
        var text = new StringBuilder();
        for (ReadOnlyMemory<byte> block; !(block = await init.ReadAsync(fd, 8192)).IsEmpty;)
        {
            text.Append(Encoding.UTF8.GetString(block.Span));
        }

        await init.CloseAsync(fd);
        return text.ToString();
    }

    private async Task WriteAsync(string path, byte[] contents)
    {
        int fd = await init.CreateAsync(path, NinePConstants.OWRITE, 0b111_111_101);
        await init.WriteAsync(fd, contents);
        await init.CloseAsync(fd);
    }
}
