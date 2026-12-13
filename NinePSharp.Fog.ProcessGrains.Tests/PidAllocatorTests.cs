using System.Collections.Concurrent;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-001: one cluster-wide PID source, unique under concurrency.</summary>
public sealed class PidAllocatorTests
{
    [Fact]
    public void ReserveReturnsDistinctPositiveIds()
    {
        var allocator = new PidAllocator();

        long[] pids = Enumerable.Range(0, 1000).Select(_ => allocator.Reserve()).ToArray();

        Assert.Equal(1000, pids.Distinct().Count());
        Assert.All(pids, pid => Assert.True(pid > 0));
    }

    [Fact]
    public void FirstReservationIsTheFirstId()
    {
        var allocator = new PidAllocator(7);

        Assert.Equal(7, allocator.First);
        Assert.Equal(7, allocator.Reserve());
        Assert.Equal(8, allocator.Reserve());
    }

    [Fact]
    public void ReserveIsUniqueWhenCalledConcurrently()
    {
        var allocator = new PidAllocator();
        var pids = new ConcurrentBag<long>();

        Parallel.For(0, 1000, _ => pids.Add(allocator.Reserve()));

        Assert.Equal(1000, pids.Distinct().Count());
    }
}
