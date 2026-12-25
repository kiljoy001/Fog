using System.Reflection;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel.Tests.Support;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

public sealed class ProcessTests
{
    private const string TmGmt = "GMT 0 GMT 0\n0\n\n";

    // bootrc's lines: mntgen run for /n, /mnt and /mnt/exportfs in turn, and the service each posts
    // made writable by all, unless it failed.
    [Fact]
    public async Task BootRunsMntgenForEachMountPointAndOpensWhatEachPosts()
    {
        var runs = new List<string>();
        var programs = new Dictionary<string, ProgramMain>
        {
            ["mntgen"] = async (process, argv) =>
            {
                runs.Add(string.Join(' ', argv));

                // What it leaves open, as a server does, is in its own descriptors, not init's.
                await process.CreateAsync($"/srv/{argv[2]}", NinePSharp.Constants.NinePConstants.OWRITE, 0b110_000_000);
                process.Exits(argv[2] == "slashmnt" ? "failed" : null);
            },
        };
        Process init = await FogKernel.InMemory(programs, "glenda").BootAsync();
        Assert.Equal(["mntgen -s slashn /n", "mntgen -s slashmnt /mnt", "mntgen -s mntexport /mnt/exportfs"], runs);
        Assert.Equal(0b110_110_110u, (await init.StatAsync("/srv/slashn")).Mode & 0b111_111_111);
        Assert.Equal(0b110_000_000u, (await init.StatAsync("/srv/slashmnt")).Mode & 0b111_111_111);
        Assert.Equal(0b110_110_110u, (await init.StatAsync("/srv/mntexport")).Mode & 0b111_111_111);
        Assert.Equal("glenda", (await init.StatAsync("/srv/slashn")).Uid);
        Assert.Equal(0, await init.OpenAsync("/dev/null", NinePSharp.Constants.NinePConstants.OREAD));
        await Assert.ThrowsAsync<SyscallException>(() => init.WaitAsync().WaitAsync(KernelDriver.Bound));
    }

    // init's cpenv: $timezone is /adm/timezone/local, which a first boot makes GMT.
    [Fact]
    public async Task InitCopiesTheLocalZoneToTimezone()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.OpenAsync("/env/timezone", NinePSharp.Constants.NinePConstants.OREAD);
        Assert.Equal("GMT 0 GMT 0\n0\n\n", System.Text.Encoding.UTF8.GetString((await init.ReadAsync(fd, 100)).Span));
    }

    // dirreadall: what came before a read that fails is kept, and only a first read's failure is
    // the call's. The pipe is read once first, so that a pipe that gave the same block again would
    // give the directory read that byte, which is no entry, rather than the entry for ever.
    [Fact]
    public async Task ADirectoryReadKeepsTheEntriesBeforeAReadThatFails()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        init.Notify(note => note == "interrupt");
        (int r, int w) = await init.PipeAsync();
        await init.WriteAsync(w, "-"u8.ToArray()).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("-", System.Text.Encoding.UTF8.GetString((await init.ReadAsync(r, 8192).AsTask().WaitAsync(TimeSpan.FromSeconds(5))).Span));
        var stat = new NinePSharp.Messages.Stat(0, 0, 0, new NinePSharp.Constants.Qid(NinePSharp.Constants.QidType.QTFILE, 0, 1), 0b110_100_100, 0, 0, 0, "x", "glenda", "glenda", "glenda");
        await init.WriteAsync(w, KernelFileStats.Encode(stat)).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Task<IReadOnlyList<NinePSharp.Messages.Stat>> kept = init.DirReadAsync(r).AsTask();
        await Task.Delay(100);
        Assert.True(init.PostNote("interrupt"));
        Assert.Equal(["x"], (await kept.WaitAsync(TimeSpan.FromSeconds(5))).Select(entry => entry.Name));

        Task<IReadOnlyList<NinePSharp.Messages.Stat>> none = init.DirReadAsync(r).AsTask();
        await Task.Delay(100);
        Assert.True(init.PostNote("interrupt"));
        Assert.Equal("interrupted", (await Assert.ThrowsAsync<SyscallException>(() => none.WaitAsync(TimeSpan.FromSeconds(5)))).Message);
    }

    // Each call is named in the state its status shows as sysctab names it, the state before it
    // given back as it returns; a call to the host keeps the state of the call it is made in.
    [Fact]
    public async Task EachCallIsNamedAsSysctabNamesIt()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var names = new List<string?>();
        kernel.Traced = (p, state) =>
        {
            if (p == init)
            {
                names.Add(state);
            }
        };

        int fd = await init.CreateAsync("/tmp/t", NinePConstants.ORDWR, 0b110_110_110);
        await init.PWriteAsync(fd, "x"u8.ToArray(), 0);
        await init.PReadAsync(fd, 1, 0);
        NinePSharp.Messages.Stat stat = await init.FStatAsync(fd);
        await init.SeekAsync(fd, 0, 0);
        await init.Fd2PathAsync(fd);
        await init.IoUnitAsync(fd);
        int dup = await init.DupAsync(fd, -1);
        await init.RenumberAsync(dup, 9);
        await init.CloseAsync(9);
        await init.FWStatAsync(fd, stat);
        await init.CloseAsync(fd);
        await init.StatAsync("/tmp/t");
        await init.WStatAsync("/tmp/t", stat);
        await init.CloseAsync(await init.OpenAsync("/tmp/t", NinePConstants.OREAD));
        await init.PipeAsync();
        await init.ChdirAsync("/tmp");
        await init.BindAsync("/tmp", "/mnt", NinePSharp.Namespaces.MountFlags.Replace);
        await init.UnmountAsync("/tmp", "/mnt");
        await init.RemoveAsync("/tmp/t");
        await init.RforkAsync(RforkFlags.Fdg);
        init.Fork(RforkFlags.Proc, _ => Task.CompletedTask);
        await init.WaitAsync().WaitAsync(KernelDriver.Bound);
        await init.SleepAsync(0);
        await init.AlarmAsync(0);
        init.Millisec();
        await init.HostAsync(_ => Task.FromResult(0)).WaitAsync(KernelDriver.Bound);
        init.ForkEnvironment(RforkFlags.Fdg);
        init.RootAtDirectory();
        Assert.Equal(
            "Create Pwrite Pread Fstat Seek Fd2path Iounit Dup Dup Close Fwstat Close Stat Wstat Open Close Pipe Chdir Bind Open Close Unmount Remove Rfork Rfork Await Sleep Alarm Millisec none Rfork Rfork",
            string.Join(' ', names.Select(n => n ?? "none")));
    }

    // A boot writes /lib/namespace and /adm/timezone/GMT again, and keeps the local zone an earlier
    // boot left, which init copies to $timezone; the first boot makes local GMT.
    [Fact]
    public async Task ABootRewritesTheNamespaceAndGmtAndKeepsLocal()
    {
        var files = new RamFs("ram", "#R", "none");
        Process first = await new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root).BootAsync();
        Assert.Equal(TmGmt, await TextAsync(first, "/adm/timezone/local"));
        Assert.Equal(TmGmt, await TextAsync(first, "/env/timezone"));
        await WriteAsync(first, "/adm/timezone/local", "EST -18000 EDT -14400\n");
        await WriteAsync(first, "/adm/timezone/GMT", "changed");
        await WriteAsync(first, "/lib/namespace", "changed");

        Process second = await new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root).BootAsync();
        Assert.Equal(TmGmt, await TextAsync(second, "/adm/timezone/GMT"));
        Assert.Equal(FogKernel.NamespaceFile, await TextAsync(second, "/lib/namespace"));
        Assert.Equal("EST -18000 EDT -14400\n", await TextAsync(second, "/adm/timezone/local"));
        Assert.Equal("EST -18000 EDT -14400\n", await TextAsync(second, "/env/timezone"));
        Assert.True(((await second.StatAsync("/adm/timezone")).Qid.Type & QidType.QTDIR) != 0);
    }

    // A process in none of its calls is Running in its status.
    [Fact]
    public async Task AProcessInNoCallIsRunning()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var waiting = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        long pid = init.Fork(RforkFlags.Proc, async _ =>
        {
            started.SetResult();
            await waiting.Task;
        });
        await started.Task.WaitAsync(KernelDriver.Bound);
        int fd = await init.OpenAsync($"/proc/{pid}/status", NinePConstants.OREAD);
        string status = System.Text.Encoding.UTF8.GetString((await init.ReadAsync(fd, 512)).Span);
        waiting.SetResult();
        Assert.Equal("Running", status[56..63]);
    }

    // A process in one of its calls has the call's name for its state, as devproc gives psstate.
    [Fact]
    public async Task AProcessInACallHasTheCallsNameInItsStatus()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var started = new TaskCompletionSource();
        long pid = init.Fork(RforkFlags.Proc, async child =>
        {
            started.SetResult();
            await child.SleepAsync(2000);
        });
        await started.Task.WaitAsync(KernelDriver.Bound);
        string state = "Running";
        for (int i = 0; i < 100 && state.TrimEnd() == "Running"; i++)
        {
            await Task.Delay(10);
            int fd = await init.OpenAsync($"/proc/{pid}/status", NinePConstants.OREAD);
            state = System.Text.Encoding.UTF8.GetString((await init.ReadAsync(fd, 512)).Span)[56..67];
            await init.CloseAsync(fd);
        }

        Assert.Equal("Sleep      ", state);
        await init.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ExecWithoutArgumentsIsABadArgument()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var error = await Assert.ThrowsAsync<SyscallException>(() => init.ExecAsync("/bin/true", []));
        Assert.Equal("bad arg in system call", error.Message);
    }

    [Fact]
    public async Task AStatRecordIsSizedForItsStrings()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync();
        Assert.Equal(49 + "tmp".Length + (3 * "glenda".Length), (await init.StatAsync("/tmp")).Size);
    }

    // sysstat names the entry by pathlast of the name the file was reached by: nothing for /, and
    // the record's size follows the name.
    [Fact]
    public async Task AStatIsNamedByTheLastElementOfTheNameItWasReachedBy()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync();
        await init.ChdirAsync("/tmp");
        Assert.Equal(
            [string.Empty, string.Empty, "tmp", "tmp", "#c", "cons", "tmp"],
            new[] { await init.StatAsync("/"), await init.StatAsync("/tmp/.."), await init.StatAsync("/tmp/"), await init.StatAsync("."), await init.StatAsync("#c"), await init.StatAsync("#c/cons"), await init.StatAsync("../tmp") }.Select(d => d.Name));
        Assert.Equal((await init.StatAsync("/tmp")).Size - "tmp".Length, (await init.StatAsync("/")).Size);
    }

    // A directory read's records carry the type and dev a stat of each file gives, as devdir's do.
    [Fact]
    public async Task ADirectoryReadGivesEachEntryItsDevice()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync();
        int fd = await init.OpenAsync("/dev", NinePSharp.Constants.NinePConstants.OREAD);
        NinePSharp.Messages.Stat cons = (await init.DirReadAsync(fd)).Single(d => d.Name == "cons");
        NinePSharp.Messages.Stat stat = await init.StatAsync("/dev/cons");
        Assert.Equal(('c', stat.Dev), ((char)cons.Type, cons.Dev));
    }

    // create with OEXCL refuses a file that is there, a device's or the store's, by its name.
    [Fact]
    public async Task AnExclusiveCreateOfAFileThatIsThereIsRefused()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        await init.CloseAsync(await init.CreateAsync("/tmp/x", NinePConstants.OWRITE, 0b110_110_110));
        foreach (string path in new[] { "/tmp/x", "/dev/null" })
        {
            Assert.Equal($"file already exists: '{path}'", (await Assert.ThrowsAsync<SyscallException>(async () => await init.CreateAsync(path, NinePConstants.OREAD | NinePConstants.OEXCL, 0b110_110_110))).Message);
        }
    }

    // sysseek refuses a pipe, whichever end and wherever to, and a closed descriptor as fdtochan does.
    [Fact]
    public async Task ASeekOnAPipeIsRefused()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var (first, second) = await init.PipeAsync();
        foreach ((int fd, int whence) in new[] { (first, 0), (second, 2) })
        {
            Assert.Equal("seek on a stream", (await Assert.ThrowsAsync<SyscallException>(async () => await init.SeekAsync(fd, 0, whence))).Message);
        }

        Assert.Equal("fd out of range or not open", (await Assert.ThrowsAsync<SyscallException>(async () => await init.SeekAsync(9, 0, 0))).Message);
        Assert.Equal(0, await init.SeekAsync(await init.OpenAsync("/dev/null", 0), 0, 2));
    }

    [Fact]
    public void NullDirSetsEveryNumberToAllOnesAndEveryStringEmpty()
    {
        NinePSharp.Messages.Stat dir = Process.NullDir;
        Assert.Equal((ushort.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, ulong.MaxValue), (dir.Type, dir.Dev, dir.Mode, dir.Atime, dir.Mtime, dir.Length));
        Assert.Equal((0xFF, uint.MaxValue, ulong.MaxValue), ((int)dir.Qid.Type, dir.Qid.Version, dir.Qid.Path));
        Assert.All(new[] { dir.Name, dir.Uid, dir.Gid, dir.Muid }, Assert.Empty);
    }

    [Fact]
    public async Task ForkRejectsFlagsTheKernelDoesNotImplement()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var error = Assert.Throws<NotSupportedException>(() => init.Fork((RforkFlags)(1 << 20), process => Task.CompletedTask));
        Assert.Equal("rfork flags 1048576 are not implemented", error.Message);
    }

    [Fact]
    public async Task APipeDescriptorReportsItsReadinessAndAnyOtherNone()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var (first, second) = await init.PipeAsync();
        await init.WriteAsync(first, "go"u8.ToArray()).AsTask().WaitAsync(KernelDriver.Bound);
        Assert.Equal((2L, false), await init.PipeReadinessAsync(second));
        await init.CloseAsync(first);
        Assert.Equal((2L, true), await init.PipeReadinessAsync(second));
        Assert.Null(await init.PipeReadinessAsync(await init.OpenAsync("/dev/null", 0)));
        Assert.Equal("fd out of range or not open", (await Assert.ThrowsAsync<SyscallException>(async () => await init.PipeReadinessAsync(9))).Message);
    }

    [Fact]
    public async Task DescriptorSinkRecordsOpenCreateCloseDupRenumberSeekAndAdvancingIo()
    {
        var sink = new RecordingSink();
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), descriptorSink: sink).BootAsync();
        await init.ChdirAsync("/tmp");
        sink.Clear();
        int opened = await init.OpenAsync("/tmp", NinePConstants.OREAD);
        Assert.Contains(sink.Installs, entry => entry.Fd == opened && entry.Path == "/tmp" && entry.Mode == NinePConstants.OREAD && entry.Offset == 0 && !entry.CloseOnExec);
        sink.Clear();
        int relative = await init.OpenAsync(".", NinePConstants.OREAD);
        Assert.Contains(sink.Installs, entry => entry.Fd == relative && entry.Path == "/tmp");
        sink.Clear();
        MethodInfo install = typeof(Process).GetMethod("SinkInstallAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (ValueTask)install.Invoke(init, [opened, null, NinePConstants.OREAD, 0L, false])!;
        Assert.Contains(sink.Installs, entry => entry.Fd == opened && entry.Path is null);
        sink.Clear();
        int created = await init.CreateAsync("/tmp/sink", NinePConstants.ORDWR, 0b110_110_110);
        Assert.Contains(sink.Installs, entry => entry.Fd == created && entry.Path == "/tmp/sink" && entry.Mode == NinePConstants.ORDWR && entry.Offset == 0 && !entry.CloseOnExec);
        sink.Clear();
        await init.CloseAsync(created);
        Assert.Contains(created, sink.Closes);
        int file = await init.OpenAsync("/tmp/sink", NinePConstants.ORDWR);
        sink.Clear();
        await init.PWriteAsync(file, "abc"u8.ToArray(), -1);
        Assert.Contains((file, 3L), sink.Offsets);
        sink.Clear();
        await init.PWriteAsync(file, "d"u8.ToArray(), 0);
        Assert.Empty(sink.Offsets);
        sink.Clear();
        await init.SeekAsync(file, 2, 0);
        Assert.Contains((file, 2L), sink.Offsets);
        sink.Clear();
        int duplicate = await init.DupAsync(file, -1);
        Assert.Contains((file, duplicate), sink.Duplicates);
        sink.Clear();
        await init.RenumberAsync(duplicate, 10);
        Assert.Contains((duplicate, 10), sink.Renumbers);
        sink.Clear();
        await init.CloseAsync(10);
        Assert.Contains(10, sink.Closes);
        int reading = await init.OpenAsync("/tmp/sink", NinePConstants.OREAD);
        sink.Clear();
        await init.PReadAsync(reading, 1, -1);
        Assert.Contains((reading, 1L), sink.Offsets);
        sink.Clear();
        await init.PReadAsync(reading, 1, 0);
        Assert.Empty(sink.Offsets);
    }

    [Fact]
    public async Task FauthAndMountNameTheirTraceStates()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>());
        Process init = await kernel.BootAsync();
        var names = new List<string?>();
        kernel.Traced = (process, state) =>
        {
            if (process == init)
            {
                names.Add(state);
            }
        };

        await Assert.ThrowsAsync<SyscallException>(() => init.FauthAsync(99, "x").AsTask());
        await Assert.ThrowsAsync<SyscallException>(() => init.MountAsync(99, -1, "/n", MountFlags.Replace, "x").AsTask());

        Assert.Contains("Fauth", names);
        Assert.Contains("Mount", names);
    }

    [Fact]
    public async Task FailedMountsReleaseTheirDescriptorLeases()
    {
        var files = new OpenCounter();
        var kernel = new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root, "none");
        Process init = await kernel.BootAsync();
        await init.CloseAsync(await init.CreateAsync("/tmp/m", NinePConstants.ORDWR, 0b110_110_110));
        int before = files.Open;
        int transport = await init.OpenAsync("/tmp/m", NinePConstants.ORDWR);
        int badAuth = await init.OpenAsync("/tmp/m", NinePConstants.OREAD);

        await Assert.ThrowsAsync<SyscallException>(() => init.MountAsync(transport, badAuth, "/n", MountFlags.Replace, "x").AsTask());
        await init.CloseAsync(badAuth);
        await init.CloseAsync(transport);
        Assert.Equal(before, files.Open);

        int readOnly = await init.OpenAsync("/tmp/m", NinePConstants.OREAD);
        await Assert.ThrowsAsync<SyscallException>(() => init.MountAsync(readOnly, -1, "/n", MountFlags.Replace, "x").AsTask());
        await init.CloseAsync(readOnly);
        Assert.Equal(before, files.Open);
    }

    [Fact]
    public async Task GroupPlaneStatsAreUsedForNonKernelProviders()
    {
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "eve");
        await kernel.BootAsync();
        typeof(FogKernel).GetField("<NamespaceDataPlane>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(kernel, new FakePlane());
        var fake = new ResourceHandle(new ResourceIdentity("fake", "#f", 0), QidType.QTDIR);
        VProcess vprocess = kernel.Table.CreateInitial(new NamespaceNavigator(new MountTable(), kernel.Files).Attach(fake));
        Process probe = kernel.CreateProcess(vprocess, null, "probe", "eve", 0);
        int fd = await probe.OpenAsync("/", NinePConstants.OREAD);

        NinePSharp.Messages.Stat stat = await probe.FStatAsync(fd);

        Assert.Equal((ushort)'f', stat.Type);
    }

    [Fact]
    public async Task EnvironmentProviderUsesTheProcessesEnvironment()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/env/beside", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(fd, "value"u8.ToArray());
        await init.CloseAsync(fd);

        int read = await init.OpenAsync("/env/beside", NinePConstants.OREAD);

        Assert.Equal("value", System.Text.Encoding.UTF8.GetString((await init.ReadAsync(read, 16)).Span));
        await Assert.ThrowsAsync<SyscallException>(() => init.StatAsync("/beside").AsTask());
    }

    [Fact]
    public async Task ExecLoadedClosesOnExecSetsTextArgsAndClearsNotify()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.OpenAsync("/dev/null", NinePConstants.OREAD | NinePConstants.OCEXEC);
        Func<string, bool> handler = _ => true;
        init.Notify(handler);
        string? text = null;
        string? args = null;
        Func<string, bool>? previous = handler;
        bool closed = false;

        ExitException error = await Assert.ThrowsAsync<ExitException>(() => init.ExecLoadedAsync(
            async (process, _) =>
            {
                text = process.Text;
                args = process.Args;
                previous = process.Notify(null);
                try
                {
                    await process.CloseAsync(fd);
                }
                catch (SyscallException)
                {
                    closed = true;
                }
            },
            "/bin/tool",
            ["tool", "arg"]));

        Assert.Equal("tool", text);
        Assert.Contains("tool", args, StringComparison.Ordinal);
        Assert.Contains("arg", args, StringComparison.Ordinal);
        Assert.Null(previous);
        Assert.True(closed);
        Assert.Equal("main", error.Message);
    }

    [Fact]
    public async Task PipeHostInstallsBothEndsReaderAndWriterThroughTheSink()
    {
        var sink = new RecordingSink();
        var host = new FakePipeHost();
        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(), descriptorSink: sink, pipeHost: host);
        Process init = await kernel.BootAsync();
        sink.Clear();

        (int first, int second) = await init.PipeAsync();

        Assert.Contains(sink.Installs, entry => entry.Fd == first && entry.Path is null && entry.Mode == NinePConstants.OREAD && entry.Offset == 0 && !entry.CloseOnExec);
        Assert.Contains(sink.Installs, entry => entry.Fd == second && entry.Path is null && entry.Mode == NinePConstants.OWRITE && entry.Offset == 0 && !entry.CloseOnExec);
        await init.CloseAsync(first);
        await init.CloseAsync(second);
        sink.Clear();

        (int write, string readId) = await init.InstallWritingPipeAsync();

        Assert.Contains(sink.Installs, entry => entry.Fd == write && entry.Path is null && entry.Mode == NinePConstants.OWRITE && entry.Offset == 0 && !entry.CloseOnExec);
        Assert.Equal(host.LastRead!.Resource.Identity.Device, readId);
        await init.CloseAsync(write);
        var states = new List<string?>();
        kernel.Traced = (process, state) =>
        {
            if (process == init)
            {
                states.Add(state);
            }
        };
        sink.Clear();

        int reader = await init.InstallPipeReaderAsync();

        Assert.Contains(sink.Installs, entry => entry.Fd == reader && entry.Path is null && entry.Mode == NinePConstants.OREAD && entry.Offset == 0 && !entry.CloseOnExec);
        Assert.Contains("Pipe", states);
        await init.CloseAsync(reader);
    }

    [Fact]
    public async Task PipeHostClosesItsFirstEndAndRethrowsWhenTheSinkFails()
    {
        var sink = new FailingSink();
        var host = new FakePipeHost();
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), descriptorSink: sink, pipeHost: host).BootAsync();
        sink.InstallCalls.Clear();
        sink.Closed.Clear();
        sink.Throw = true;

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(() => init.PipeAsync().AsTask());

        Assert.Equal("sink failed", error.Message);
        Assert.Single(sink.InstallCalls);
        Assert.Contains(sink.InstallCalls[0], sink.Closed);
    }

    [Fact]
    public async Task PipeHostRefusesWhenNoDescriptorIsFree()
    {
        var host = new FakePipeHost();
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), pipeHost: host).BootAsync();
        DescriptorGroup group = init.Kernel.Table.Get(init.Pid).Descriptors;
        FieldInfo capacityField = typeof(DescriptorGroup).GetField("capacity", BindingFlags.Instance | BindingFlags.NonPublic)!;
        object? original = capacityField.GetValue(group);
        capacityField.SetValue(group, -100);
        try
        {
            SyscallException error = await Assert.ThrowsAsync<SyscallException>(() => init.PipeAsync().AsTask());

            Assert.Equal(Errors.NoFd, error.Message);
            Assert.NotEmpty(host.Closed);
        }
        finally
        {
            capacityField.SetValue(group, original);
        }
    }

    [Fact]
    public async Task ImportDescriptorReusesTheTargetAndClosesTheTemporaryDescriptor()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int file = await init.CreateAsync("/tmp/import", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(file, "abc"u8.ToArray());
        await init.CloseAsync(file);
        DescriptorGroup group = init.Kernel.Table.Get(init.Pid).Descriptors;
        int[] before = group.Snapshot().Select(slot => slot.Number).Order().ToArray();

        await init.ImportDescriptorAsync(15, "/tmp/import", NinePConstants.OREAD, 2);

        int[] after = group.Snapshot().Select(slot => slot.Number).Order().ToArray();
        Assert.Equal(before.Append(15).Order().ToArray(), after);
        Assert.Equal("c", System.Text.Encoding.ASCII.GetString((await init.ReadAsync(15, 10)).Span));
        await init.CloseAsync(15);
    }

    [Fact]
    public async Task KillPostsTheKillNoteAndForkProcessReturnsTheChild()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        Process child = init.ForkProcess(RforkFlags.Proc, async process => await process.SleepAsync(60000));

        child.Kill();

        Waitmsg wait = await init.WaitAsync().WaitAsync(KernelDriver.Bound);
        Assert.Equal(child.Pid, wait.Pid);
        Assert.Contains("kill", wait.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstallStreamLeavesItsDescriptorOpenAcrossExec()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = init.InstallStream(new MemoryStream());
        bool open = false;

        await Assert.ThrowsAsync<ExitException>(() => init.ExecLoadedAsync(
            async (process, _) =>
            {
                await process.CloseAsync(fd);
                open = true;
            },
            "/bin/tool",
            ["tool"]));

        Assert.True(open);
    }

    private static async Task<string> TextAsync(Process p, string path)
    {
        int fd = await p.OpenAsync(path, NinePConstants.OREAD);
        string text = System.Text.Encoding.UTF8.GetString((await p.ReadAsync(fd, 8192)).Span);
        await p.CloseAsync(fd);
        return text;
    }

    private static async Task WriteAsync(Process p, string path, string text)
    {
        int fd = await p.OpenAsync(path, NinePConstants.OWRITE | NinePConstants.OTRUNC);
        await p.WriteAsync(fd, System.Text.Encoding.UTF8.GetBytes(text));
        await p.CloseAsync(fd);
    }

    private sealed class FakePlane : INamespaceDataPlane
    {
        public ValueTask<NamespaceChannel> AttachAsync(ResourceHandle root, CancellationToken cancellationToken)
            => ValueTask.FromResult(NamespaceChannel.Restore([new ChannelFrame("/", root)]));

        public ValueTask<NamespaceWalkResult> WalkAsync(NamespaceChannel channel, IReadOnlyList<string> names, CancellationToken cancellationToken)
            => ValueTask.FromResult(new NamespaceWalkResult(channel, []));

        public ValueTask<ResourceOpenHandle> OpenAsync(NamespaceChannel channel, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult(new ResourceOpenHandle(channel.Current, "fake", mode, 0));

        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle handle, ulong offset, uint count, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<ResourceStat>> ReadDirectoryAsync(NamespaceChannel channel, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<uint> WriteAsync(ResourceOpenHandle handle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask<ResourceStat> StatAsync(NamespaceChannel channel, CancellationToken cancellationToken)
            => ValueTask.FromResult(new ResourceStat(channel.Current, "fake", 0b100_100_100, 0, 0, 0, "eve", "eve", "eve"));

        public ValueTask<ResourceStat> StatAsync(ResourceOpenHandle handle, CancellationToken cancellationToken)
            => ValueTask.FromResult(new ResourceStat(handle.Resource, "fake", 0b100_100_100, 0, 0, 0, "eve", "eve", "eve"));

        public ValueTask<NamespaceCreateResult> CreateAndOpenAsync(NamespaceChannel channel, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask ClunkAsync(ResourceOpenHandle handle, ResourceOperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();

        public ValueTask RemoveAsync(NamespaceChannel channel, ResourceOpenHandle handle, ResourceOperationContext context, CancellationToken cancellationToken)
            => throw new NotSupportedException();
    }

    private sealed class RecordingSink : IDescriptorGroupSink
    {
        public List<(int Fd, string? Path, int Mode, long Offset, bool CloseOnExec)> Installs { get; } = [];

        public List<int> Closes { get; } = [];

        public List<(int Source, int Destination)> Duplicates { get; } = [];

        public List<(int Source, int Destination)> Renumbers { get; } = [];

        public List<(int Fd, long Offset)> Offsets { get; } = [];

        public ValueTask InstallAsync(int fd, string? path, int mode, long offset, bool closeOnExec)
        {
            Installs.Add((fd, path, mode, offset, closeOnExec));
            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(int fd)
        {
            Closes.Add(fd);
            return ValueTask.CompletedTask;
        }

        public ValueTask DuplicateAsync(int source, int destination)
        {
            Duplicates.Add((source, destination));
            return ValueTask.CompletedTask;
        }

        public ValueTask RenumberAsync(int source, int destination)
        {
            Renumbers.Add((source, destination));
            return ValueTask.CompletedTask;
        }

        public ValueTask OffsetAsync(int fd, long offset)
        {
            Offsets.Add((fd, offset));
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<DescriptorSlotInfo>> SnapshotAsync()
            => ValueTask.FromResult<IReadOnlyList<DescriptorSlotInfo>>([]);

        public void Clear()
        {
            Installs.Clear();
            Closes.Clear();
            Duplicates.Clear();
            Renumbers.Clear();
            Offsets.Clear();
        }
    }

    private sealed class FakePipeHost : IPipeHost
    {
        private long sequence;

        public string Provider => "pipehost";

        public IResourceDataOperations Operations { get; } = new RootDevice(() => "glenda");

        public List<ResourceOpenHandle> Closed { get; } = [];

        public ResourceOpenHandle? LastRead { get; private set; }

        public ValueTask<(ResourceOpenHandle Read, ResourceOpenHandle Write)> CreateAsync(CancellationToken cancellationToken)
        {
            ResourceOpenHandle read = Handle("read", NinePConstants.OREAD);
            ResourceOpenHandle write = Handle("write", NinePConstants.OWRITE);
            LastRead = read;
            return ValueTask.FromResult((read, write));
        }

        public ValueTask<ResourceOpenHandle> CreateReaderAsync(CancellationToken cancellationToken)
            => ValueTask.FromResult(Handle("reader", NinePConstants.OREAD));

        public ValueTask CloseAsync(ResourceOpenHandle handle, CancellationToken cancellationToken)
        {
            Closed.Add(handle);
            return ValueTask.CompletedTask;
        }

        private ResourceOpenHandle Handle(string prefix, byte mode)
        {
            string id = prefix + "-" + (++sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return new ResourceOpenHandle(new ResourceHandle(new ResourceIdentity(Provider, id, 0), QidType.QTFILE), id, mode, 0);
        }
    }

    private sealed class FailingSink : IDescriptorGroupSink
    {
        public List<int> InstallCalls { get; } = [];

        public List<int> Closed { get; } = [];

        public bool Throw { get; set; }

        public ValueTask InstallAsync(int fd, string? path, int mode, long offset, bool closeOnExec)
        {
            InstallCalls.Add(fd);
            if (Throw)
            {
                throw new SyscallException("sink failed");
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(int fd)
        {
            Closed.Add(fd);
            return ValueTask.CompletedTask;
        }

        public ValueTask DuplicateAsync(int source, int destination) => ValueTask.CompletedTask;

        public ValueTask RenumberAsync(int source, int destination) => ValueTask.CompletedTask;

        public ValueTask OffsetAsync(int fd, long offset) => ValueTask.CompletedTask;

        public ValueTask<IReadOnlyList<DescriptorSlotInfo>> SnapshotAsync()
            => ValueTask.FromResult<IReadOnlyList<DescriptorSlotInfo>>([]);
    }
}
