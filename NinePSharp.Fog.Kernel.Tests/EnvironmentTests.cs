using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

/// <summary>
/// A process's environments, the kernel groups a Dis Prog runs its calls in: hidden from /proc,
/// ended by EndEnvironmentAsync, which closes what only it held.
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

    private static async Task<Process> BootAsync()
    {
        var files = new RamFs("ram", "#R", "glenda");
        var kernel = new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root, "glenda");
        return await kernel.BootAsync();
    }
}
