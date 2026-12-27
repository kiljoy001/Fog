using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

/// <summary>
/// A process's environments, the kernel groups a Dis Prog runs its calls in: hidden from /proc,
/// ended by EndEnvironmentAsync, which closes what only it held; and the rest of what a Dis
/// program asks of its process: pctl(NEWNS)'s new root, pctl(NODEVS), a device of its own, and
/// the numbers a Prog is given.
/// </summary>
public sealed class EnvironmentTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    // An environment has no task of its own for a note to end, so its end interrupts a read still
    // waiting in it, as the pipe it reads has a writer that only the end lets go.
    [Fact]
    public async Task AnEnvironmentsEndInterruptsACallStillWaitingInIt()
    {
        Process init = await BootAsync();
        Process environment = init.ForkEnvironment(RforkFlags.Fdg);
        (int reader, int writer) = await environment.PipeAsync();
        Task<ReadOnlyMemory<byte>> read = environment.ReadAsync(reader, 10).AsTask();
        Assert.False(read.IsCompleted);

        await environment.EndEnvironmentAsync().AsTask().WaitAsync(Bound);

        SyscallException interrupted = await Assert.ThrowsAsync<SyscallException>(() => read.WaitAsync(Bound));
        Assert.Equal(Errors.Interrupted, interrupted.Message);
        Assert.True(environment.Ended);
        _ = writer;
    }

    // Ending one twice, or one already ended, does nothing more.
    [Fact]
    public async Task AnEnvironmentEndsOnce()
    {
        Process init = await BootAsync();
        Process environment = init.ForkEnvironment(RforkFlags.Fdg);

        await environment.EndEnvironmentAsync();
        await environment.EndEnvironmentAsync();

        Assert.True(environment.Ended);
        Assert.False(init.Ended);
    }

    // A Prog's environment has no memory, wait or note group of its own to make, so rfork's RFMEM,
    // RFNOWAIT and RFNOTEG are each refused, as are flags rfork itself refuses.
    [Theory]
    [InlineData(RforkFlags.Mem)]
    [InlineData(RforkFlags.Nowait)]
    [InlineData(RforkFlags.Noteg)]
    [InlineData(RforkFlags.Fdg | RforkFlags.Cfdg)]
    public async Task AnEnvironmentRefusesFlagsItCannotHonour(RforkFlags flags)
    {
        Process init = await BootAsync();

        SyscallException refused = Assert.Throws<SyscallException>(() => init.ForkEnvironment(flags));

        Assert.Equal(Errors.BadArg, refused.Message);
    }

    // RFNOMNT in an environment's flags leaves it only the devices nomntdevs leaves; without it,
    // it attaches as its maker does.
    [Fact]
    public async Task AnEnvironmentMadeWithNomntAttachesNoOtherDevice()
    {
        Process init = await BootAsync();
        Process mounting = init.ForkEnvironment(RforkFlags.Nameg);
        Process confined = init.ForkEnvironment(RforkFlags.Nameg | RforkFlags.Nomnt);

        await mounting.BindAsync("#I", "/mnt", MountFlags.Replace);
        await confined.BindAsync("#c", "/mnt", MountFlags.Replace);

        SyscallException refused = await Assert.ThrowsAsync<SyscallException>(async () => await confined.BindAsync("#I", "/mnt", MountFlags.Replace));
        Assert.Equal(Errors.NoAttach, refused.Message);
    }

    // A namespace that could attach no devices is copied as one that still cannot; one that could
    // is copied as one that can.
    [Fact]
    public async Task AnEnvironmentsCopiedNamespaceKeepsItsMakersNodevs()
    {
        Process init = await BootAsync();
        Process free = init.ForkEnvironment(RforkFlags.Nameg);
        init.ForbidDevices();
        Process forbidden = init.ForkEnvironment(RforkFlags.Nameg);

        await free.BindAsync("#I", "/mnt", MountFlags.Replace);
        SyscallException refused = await Assert.ThrowsAsync<SyscallException>(async () => await forbidden.BindAsync("#I", "/mnt", MountFlags.Replace));

        Assert.Equal(Errors.NoAttach, refused.Message);
        Assert.False(free.SharesNamespace(init));
        Assert.True(init.ForkEnvironment(0).SharesNamespace(init));
    }

    // An environment's notes go to the handler its maker set, as a Prog's go to its process's.
    [Fact]
    public async Task AnEnvironmentsNotesGoToItsMakersHandler()
    {
        Process init = await BootAsync();
        var seen = new List<string>();
        init.Notify(note =>
        {
            lock (seen)
            {
                seen.Add(note);
            }

            return true;
        });
        Process environment = init.ForkEnvironment(0);

        Assert.True(environment.PostNote("hangup"));
        await environment.SleepAsync(0);

        lock (seen)
        {
            Assert.Equal(["hangup"], seen);
        }
    }

    // A process that is not an environment is not ended as one.
    [Fact]
    public async Task OnlyAnEnvironmentIsEndedAsOne()
    {
        Process init = await BootAsync();

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(async () => await init.EndEnvironmentAsync());

        Assert.Equal("not an environment", refused.Message);
        Assert.False(init.Ended);
    }

    // An environment that shares its maker's descriptors ends with nothing of its own to close, so
    // a read it still waits in, of a pipe its maker holds both ends of, is interrupted by the end
    // alone; it leaves the kernel's processes, with an empty status.
    [Fact]
    public async Task AnEnvironmentsEndInterruptsAReadOfDescriptorsItShares()
    {
        Process init = await BootAsync();
        (int reader, int writer) = await init.PipeAsync();
        Process environment = init.ForkEnvironment(0);
        Task<ReadOnlyMemory<byte>> read = environment.ReadAsync(reader, 10).AsTask();
        Assert.False(read.IsCompleted);

        await environment.EndEnvironmentAsync().AsTask().WaitAsync(Bound);

        SyscallException interrupted = await Assert.ThrowsAsync<SyscallException>(() => read.WaitAsync(Bound));
        Assert.Equal(Errors.Interrupted, interrupted.Message);
        Assert.True(environment.Exited);
        Assert.Equal(string.Empty, await environment.WaitForExitAsync().WaitAsync(Bound));
        Assert.Equal([reader, writer], init.OpenDescriptors());
    }

    // An environment with descriptors of its own closes them at its end: a pipe whose last writer
    // it held reads as ended.
    [Fact]
    public async Task AnEnvironmentsEndClosesTheDescriptorsItAloneHeld()
    {
        Process init = await BootAsync();
        (int reader, int writer) = await init.PipeAsync();
        Process environment = init.ForkEnvironment(RforkFlags.Fdg);
        await init.CloseAsync(writer);
        Task<ReadOnlyMemory<byte>> read = init.ReadAsync(reader, 10).AsTask();
        Assert.False(read.IsCompleted);

        await environment.EndEnvironmentAsync().AsTask().WaitAsync(Bound);

        Assert.Equal(0, (await read.WaitAsync(Bound)).Length);
    }

    // A process that ends closes the descriptors it alone held: a pipe whose last writer was the
    // child's reads as ended once the child is gone. Released tells of it.
    [Fact]
    public async Task AProcessesEndClosesTheDescriptorsItAloneHeld()
    {
        Process init = await BootAsync();
        (int reader, int writer) = await init.PipeAsync();
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<Process>(TaskCreationOptions.RunContinuationsAsynchronously);
        init.Fork(RforkFlags.Proc | RforkFlags.Fdg, self =>
        {
            started.SetResult(self);
            return go.Task;
        });
        Process child = await started.Task.WaitAsync(Bound);
        await init.CloseAsync(writer);
        Task<ReadOnlyMemory<byte>> read = init.ReadAsync(reader, 10).AsTask();
        Assert.False(read.IsCompleted);
        Assert.False(child.Released.IsCompleted);

        go.SetResult();
        await init.WaitAsync().WaitAsync(Bound);
        await child.Released.WaitAsync(Bound);

        Assert.Equal(0, (await read.WaitAsync(Bound)).Length);
    }

    // The descriptors open in a group are numbered lowest first.
    [Fact]
    public async Task OpenDescriptorsAreGivenLowestFirst()
    {
        Process init = await BootAsync();
        Process environment = init.ForkEnvironment(RforkFlags.Cfdg);

        (int reader, int writer) = await environment.PipeAsync();
        await environment.RenumberAsync(reader, 7);

        Assert.Equal([writer, 7], environment.OpenDescriptors());
    }

    // pctl(NEWNS): dot becomes the root, named / so that .. stays there, and the namespace holds no
    // mount the old one had.
    [Fact]
    public async Task ANewRootAtDotIsDotWithNoMounts()
    {
        Process init = await BootAsync();
        await MakeAsync(init);
        await init.BindAsync("/nr/sub", "/nr/m", MountFlags.Replace);
        Assert.Equal("f", (await init.StatAsync("/nr/m/f")).Name);
        await init.ChdirAsync("/nr");

        init.RootAtDirectory();

        Assert.Equal("f", (await init.StatAsync("/sub/f")).Name);
        Assert.Equal("f", (await init.StatAsync("sub/f")).Name);
        Assert.Equal("f", (await init.StatAsync("/../sub/f")).Name);
        int fd = await init.OpenAsync("sub/f", NinePConstants.OREAD);
        Assert.Equal("/sub/f", await init.Fd2PathAsync(fd));
        SyscallException unmounted = await Assert.ThrowsAsync<SyscallException>(async () => await init.StatAsync("/m/f"));
        Assert.Equal($"{Errors.NotExist}: '/m/f'", unmounted.Message);
        await init.BindAsync("#I", "/m", MountFlags.Replace);
    }

    // A namespace that could attach no devices, given a new root, still cannot.
    [Fact]
    public async Task ANewRootKeepsNodevs()
    {
        Process init = await BootAsync();
        await MakeAsync(init);
        await init.ChdirAsync("/nr");
        init.ForbidDevices();

        init.RootAtDirectory();

        SyscallException refused = await Assert.ThrowsAsync<SyscallException>(async () => await init.BindAsync("#I", "/m", MountFlags.Replace));
        Assert.Equal(Errors.NoAttach, refused.Message);
    }

    // pctl(NODEVS) leaves pipes, the environment and a bare srv to attach; srv with a spec, and
    // every other device, is refused. A namespace without nodevs attaches srv with a spec.
    [Fact]
    public async Task NodevsLeavesPipesTheEnvironmentAndABareSrv()
    {
        Process init = await BootAsync();
        Process free = init.ForkEnvironment(RforkFlags.Nameg);
        await free.BindAsync("#sname", "/mnt", MountFlags.Replace);

        init.ForbidDevices();

        foreach (string allowed in (string[])["#e", "#ename", "#s"])
        {
            await init.BindAsync(allowed, "/mnt", MountFlags.Replace);
        }

        foreach (string refused in (string[])["#sname", "#c", "#I"])
        {
            SyscallException error = await Assert.ThrowsAsync<SyscallException>(async () => await init.BindAsync(refused, "/mnt", MountFlags.Replace));
            Assert.Equal(Errors.NoAttach, error.Message);
        }
    }

    // A device of a process's own is attached by its rune and serves its provider's files; the same
    // device may be put in again, but no other device of that provider; once taken away, its files
    // are served no more.
    [Fact]
    public async Task AProcessesOwnDeviceServesItsFilesUntilTakenAway()
    {
        Process init = await BootAsync();
        var device = new RamFs("own", "#Z", "glenda");
        init.AttachDevice("Z", device.Root, device);
        init.AttachDevice("Z", device.Root, device);

        int fd = await init.CreateAsync("#Z/f", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(fd, "z"u8.ToArray());
        await init.CloseAsync(fd);
        Assert.Equal("f", (await init.ForkEnvironment(0).StatAsync("#Z/f")).Name);

        var other = new RamFs("own", "#Y", "glenda");
        InvalidOperationException clash = Assert.Throws<InvalidOperationException>(() => init.AttachDevice("Y", other.Root, other));
        Assert.Equal($"provider {other.Root.Identity.Provider} is another device's", clash.Message);

        init.DetachDevice(device.Root);
        await Assert.ThrowsAnyAsync<Exception>(async () => await init.StatAsync("#Z/f"));
    }

    // Each number reserved is the kernel's next, never one a process has.
    [Fact]
    public async Task AReservedNumberIsNoProcesses()
    {
        Process init = await BootAsync();

        int first = init.ReserveId();
        int second = init.ReserveId();

        Assert.True(second > first);
        Assert.NotEqual(init.Pid, first);
        Assert.True(init.ForkEnvironment(0).Pid > second);
    }

    private static async Task MakeAsync(Process init)
    {
        foreach (string dir in (string[])["/nr", "/nr/sub", "/nr/m"])
        {
            await init.CloseAsync(await init.CreateAsync(dir, NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_101));
        }

        await init.CloseAsync(await init.CreateAsync("/nr/sub/f", NinePConstants.OWRITE, 0b110_110_110));
    }

    private static async Task<Process> BootAsync()
    {
        var files = new RamFs("ram", "#R", "glenda");
        var kernel = new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root, "glenda");
        return await kernel.BootAsync();
    }
}
