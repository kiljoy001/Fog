using NinePSharp.Fog.Kernel.Tests.Support;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

public sealed class PipeDeviceTests
{
    private static readonly ResourceOperationContext Context = new(new ResourceOperationId("test", 1), 1, "glenda");

    [Fact]
    public async Task APipeIsReleasedWhenBothEndsAreClosed()
    {
        var device = new PipeDevice(() => "none");
        var (first, second) = device.Create();
        ResourceOpenHandle a = await device.OpenAsync(first, 2, Context, default);
        ResourceOpenHandle duplicate = await device.OpenAsync(first, 2, Context, default);
        ResourceOpenHandle b = await device.OpenAsync(second, 2, Context, default);
        await device.ClunkAsync(a, Context, default);
        Assert.Equal(1, device.Count);
        await device.ClunkAsync(b, Context, default);
        Assert.Equal(1, device.Count);
        await device.ClunkAsync(duplicate, Context, default);
        Assert.Equal(0, device.Count);
    }

    [Fact]
    public void APipeHasNoPathsToWalkCreateOrRemove()
    {
        var device = new PipeDevice(() => "none");
        ResourceHandle end = device.Create().First;
        Assert.Throws<NotSupportedException>(() => device.WalkAsync(end, "data", default));
        Assert.Throws<NotSupportedException>(() => device.ReadDirectoryAsync(end, default));
        Assert.Throws<NotSupportedException>(() => device.CreateAsync(end, "x", false, default));
        Assert.Throws<NotSupportedException>(() => device.CreateAndOpenAsync(end, "x", 0, 0, Context, default));
        Assert.Throws<NotSupportedException>(() => device.RemoveAsync(end, null, Context, default));
    }

    [Fact]
    public async Task AnEndIsReadyWithWhatIsQueuedForItAndHungUpOnceTheOtherEndIsClosed()
    {
        var device = new PipeDevice(() => "none");
        var (first, second) = device.Create();
        ResourceOpenHandle a = await device.OpenAsync(first, 2, Context, default);
        ResourceOpenHandle b = await device.OpenAsync(second, 2, Context, default);
        Assert.Equal((0L, false), device.Readiness(second));
        await device.WriteAsync(a, 0, "abc"u8.ToArray(), Context, default).AsTask().WaitAsync(KernelDriver.Bound);
        Assert.Equal((3L, false), device.Readiness(second));
        Assert.Equal((0L, false), device.Readiness(first));
        await device.ClunkAsync(a, Context, default);
        Assert.Equal((3L, true), device.Readiness(second));
        await device.ClunkAsync(b, Context, default);
    }

    // qread takes the queue's rlock, a qlock, so the readers waiting on a queue are given what comes
    // in the order they began to wait. rcpu's server relies on it: read -c waits for the rest of
    // the script on the connection that mount, run from the script's first part, then reads for
    // its 9P, and the rest of the script is read -c's.
    [Fact]
    public async Task ReadersWaitingOnAPipeAreGivenWhatComesInTheOrderTheyBeganToWait()
    {
        for (int i = 0; i < 100; i++)
        {
            var queue = new PipeQueue();
            Task<ReadOnlyMemory<byte>> first = queue.ReadAsync(100, default);
            Task<ReadOnlyMemory<byte>> second = queue.ReadAsync(100, default);
            await queue.WriteAsync("a"u8.ToArray(), default).WaitAsync(KernelDriver.Bound);
            await queue.WriteAsync("b"u8.ToArray(), default).WaitAsync(KernelDriver.Bound);
            Assert.Equal("a", Text(await first.WaitAsync(KernelDriver.Bound)));
            Assert.Equal("b", Text(await second.WaitAsync(KernelDriver.Bound)));
        }
    }

    // A reader interrupted while it waits gives up its turn, as one woken from qlock by a note
    // leaves the queue: the reader behind it is given what comes.
    [Fact]
    public async Task AReaderInterruptedWhileItWaitsLeavesWhatComesToTheNext()
    {
        var queue = new PipeQueue();
        using var interrupt = new CancellationTokenSource();
        Task<ReadOnlyMemory<byte>> first = queue.ReadAsync(100, interrupt.Token);
        Task<ReadOnlyMemory<byte>> second = queue.ReadAsync(100, default);
        await interrupt.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(KernelDriver.Bound));
        await queue.WriteAsync("a"u8.ToArray(), default).WaitAsync(KernelDriver.Bound);
        Assert.Equal("a", Text(await second.WaitAsync(KernelDriver.Bound)));
    }

    private static string Text(ReadOnlyMemory<byte> data) => System.Text.Encoding.UTF8.GetString(data.Span);
}
