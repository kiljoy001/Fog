using System.Text;
using DisVM;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Dis.Tests;

/// <summary>A Dis program's end: by a kill or a cancelled token whenever it comes, and what goes with it.</summary>
public sealed class DisProgramKillTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task AKillThatComesBeforeTheMachineRunsIsNotLost()
    {
        Process init = await BootAsync();

        // spin makes no call for a note to interrupt, so only the kill can end it.
        Process child = init.ForkProcess(RforkFlags.Fdg, process =>
        {
            process.Kill();
            return DisProgram.RunAsync(process, Module("spin"), ["spin"]);
        });

        Assert.EndsWith($" {child.Pid}: kill", await EndAsync(init), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACancelledTokenEndsAProgramAsAKill(bool before)
    {
        Process init = await BootAsync();
        using var cancel = new CancellationTokenSource();
        if (before)
        {
            await cancel.CancelAsync();
        }

        Process child = init.ForkProcess(RforkFlags.Fdg, process => DisProgram.RunAsync(process, Module("spin"), ["spin"], cancel.Token));
        if (!before)
        {
            await BindProgsAsync(child);
            await cancel.CancelAsync();
        }

        Assert.EndsWith($" {child.Pid}: kill", await EndAsync(init), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProgramsProgsAreServedUntilItEndsAndNotAfter()
    {
        Process init = await BootAsync();
        Process child = init.ForkProcess(RforkFlags.Fdg, process => DisProgram.RunAsync(process, Module("spin"), ["spin"]));
        string prog = await BindProgsAsync(child);
        Assert.Equal(["ctl", "wait"], await ListAsync(init, prog));

        child.Kill();
        await EndAsync(init);

        // The device goes a moment after the wait is answered, once the run's environments have ended.
        await Assert.ThrowsAsync<SyscallException>(async () =>
        {
            for (int i = 0; i < 200; i++)
            {
                await ListAsync(init, prog);
                await Task.Delay(10);
            }
        });
    }

    [Fact]
    public async Task WhatAnEnvironmentHoldsIsKeptUntilTheProcessHasLetGoItsOwn()
    {
        Process init = await BootAsync();
        (int ear, int mouth) = await init.PipeAsync();
        Process child = init.ForkProcess(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(mouth, 1);
            await process.CloseAsync(ear);
            await process.CloseAsync(mouth);
            await DisProgram.RunAsync(process, Module("syskill.64"), ["syskill"]);
        });
        await init.CloseAsync(mouth);
        Assert.Equal("ready\n", Encoding.UTF8.GetString((await init.ReadAsync(ear, 64).AsTask().WaitAsync(Bound)).Span));

        // Opened once syskill's reader has a descriptor group of its own: only the process holds it.
        var held = new HeldDirectory();
        child.AttachDevice("t", held.Root, held);
        await child.OpenAsync("#t", NinePConstants.OREAD);
        Task<ReadOnlyMemory<byte>> end = init.ReadAsync(ear, 64).AsTask();
        child.Kill();
        await held.Closing.WaitAsync(Bound);

        Assert.NotSame(end, await Task.WhenAny(end, Task.Delay(500)));
        held.Close();
        Assert.True((await end.WaitAsync(Bound)).IsEmpty);
    }

    private static async Task<Process> BootAsync()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        await init.CloseAsync(await init.CreateAsync("/prog", NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_101));
        for (int i = 0; i < 3; i++)
        {
            await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        }

        return init;
    }

    private static async Task<IReadOnlyList<string>> ListAsync(Process process, string path)
    {
        int fd = await process.OpenAsync(path, NinePConstants.OREAD);
        try
        {
            return [.. (await process.DirReadAsync(fd)).Select(entry => entry.Name)];
        }
        finally
        {
            await process.CloseAsync(fd);
        }
    }

    private static DisModule Module(string name)
        => DisLoader.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".dis")), name);

    // The run's #p put at /prog, once it is there in place of the kernel's own and has a Prog, whose
    // directory is given: it holds only ctl and wait, where a process's holds many files.
    private static async Task<string> BindProgsAsync(Process child)
    {
        for (int i = 0; i < 1000; i++)
        {
            await child.BindAsync("#p", "/prog", MountFlags.Replace);
            string prog = "/prog/" + (await ListAsync(child, "/prog")).FirstOrDefault();
            if ((await ListAsync(child, prog)).Count == 2)
            {
                return prog;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("the run attached no #p");
    }

    private static async Task<string> EndAsync(Process init) => (await init.WaitAsync().WaitAsync(Bound)).Message;

    // A directory whose close waits to be let through.
    private sealed class HeldDirectory : IResourceDataOperations
    {
        private readonly TaskCompletionSource closing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ResourceHandle Root { get; } = new(new ResourceIdentity("held", "#t", 0), QidType.QTDIR);

        public Task Closing => closing.Task;

        public void Close() => closed.SetResult();

        public async ValueTask ClunkAsync(ResourceOpenHandle openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
        {
            closing.TrySetResult();
            await closed.Task;
        }

        public ValueTask<ResourceOpenHandle> OpenAsync(ResourceHandle resource, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
            => ValueTask.FromResult(new ResourceOpenHandle(resource, "held", mode, 0));

        public ValueTask<ResourceStat> StatAsync(ResourceHandle resource, CancellationToken cancellationToken)
            => ValueTask.FromResult(new ResourceStat(resource, "#t", (uint)NinePConstants.FileMode9P.DMDIR | 0b101_101_101, 0, 0, 0, "none", "none", "none"));

        public ValueTask<ResourceHandle?> WalkAsync(ResourceHandle directory, string name, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<IReadOnlyList<ResourceDirectoryEntry>> ReadDirectoryAsync(ResourceHandle directory, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<ResourceHandle> CreateAsync(ResourceHandle directory, string name, bool directoryEntry, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle openHandle, ulong offset, uint count, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<uint> WriteAsync(ResourceOpenHandle openHandle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<ResourceOpenHandle> CreateAndOpenAsync(ResourceHandle directory, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask RemoveAsync(ResourceHandle resource, ResourceOpenHandle? openHandle, ResourceOperationContext context, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
