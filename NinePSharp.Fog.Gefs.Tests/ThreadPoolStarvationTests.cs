using NinePSharp.Fog.Gefs.Tests.Support;
using Xunit;

namespace NinePSharp.Fog.Gefs.Tests;

[Collection(ThreadPoolStarvationCollection.Name)]
public sealed class ThreadPoolStarvationTests
{
    [Fact]
    public void AQueueStillDrainsWithTheThreadPoolSaturated()
    {
        using var saturated = ThreadPoolSaturation.Enter();
        var device = new MemoryDevice(100);
        device.PatientFor(TimeSpan.FromSeconds(1));
        var queue = new SyncQueue(device, room: 1);

        queue.Write(0, new byte[Format.BlockSize]);
        Task fence = queue.Fence();

        Assert.True(fence.Wait(TimeSpan.FromSeconds(5)), "the fence did not come out with the thread pool saturated");
        Assert.Equal([0L], device.Written);
    }

    [Fact]
    public void AChangeStillRunsWithTheThreadPoolSaturated()
    {
        using var saturated = ThreadPoolSaturation.Enter();
        var device = new MemoryDevice(100);
        var allocator = Allocator.Ream(device, 2);
        var writer = new Writer(new object(), allocator);

        Task<int> change = writer.Run(() => 42);

        Assert.True(change.Wait(TimeSpan.FromSeconds(5)), "the change did not run with the thread pool saturated");
        Assert.Equal(42, change.Result);
    }
}
