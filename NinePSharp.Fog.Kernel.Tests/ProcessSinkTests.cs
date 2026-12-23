using NinePSharp.Constants;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

// Every descriptor change a process makes is mirrored into its shared descriptor group, and the
// implicit offset is mirrored after a read, a write or a seek that moves it.
public sealed class ProcessSinkTests
{
    [Fact]
    public async Task OpenAndCreateInstallTheDescriptorWithItsPathAndMode()
    {
        var sink = new RecordingSink();
        Process init = await Boot(sink);

        int opened = await init.OpenAsync("/dev/null", NinePConstants.OREAD);
        int created = await init.CreateAsync("/tmp/sink", NinePConstants.OWRITE, 0b110_110_110);

        Assert.Contains(sink.Installed, slot => slot.Fd == opened && slot.Path == "/dev/null" && slot.Mode == NinePConstants.OREAD);
        Assert.Contains(sink.Installed, slot => slot.Fd == created && slot.Path == "/tmp/sink" && slot.Mode == NinePConstants.OWRITE);
        Assert.All(sink.Installed, slot => Assert.False(slot.CloseOnExec));
    }

    [Fact]
    public async Task SeekReadWriteDupRenumberAndCloseReachTheSink()
    {
        var sink = new RecordingSink();
        Process init = await Boot(sink);
        int file = await init.CreateAsync("/tmp/sink", NinePConstants.ORDWR, 0b110_110_110);
        await init.WriteAsync(file, "abc"u8.ToArray());

        long moved = await init.SeekAsync(file, 0, 0);
        Assert.Contains(sink.Offsets, at => at.Fd == file && at.Offset == moved);

        await init.ReadAsync(file, 1);
        await init.WriteAsync(file, "d"u8.ToArray());
        long end = await init.SeekAsync(file, 0, 1);
        Assert.Contains(sink.Offsets, at => at.Fd == file && at.Offset == end);

        int duplicate = await init.DupAsync(file, -1);
        Assert.Contains(sink.Duplicates, pair => pair.Source == file && pair.Destination == duplicate);
        await init.RenumberAsync(duplicate, 12);
        Assert.Contains(sink.Renumbers, pair => pair.Source == duplicate && pair.Destination == 12);

        await init.CloseAsync(file);
        Assert.Contains(file, sink.Closed);
    }

    private static async Task<Process> Boot(RecordingSink sink)
        => await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), descriptorSink: sink).BootAsync();

    private sealed class RecordingSink : IDescriptorGroupSink
    {
        public List<(int Fd, string? Path, int Mode, long Offset, bool CloseOnExec)> Installed { get; } = [];

        public List<(int Fd, long Offset)> Offsets { get; } = [];

        public List<(int Source, int Destination)> Duplicates { get; } = [];

        public List<(int Source, int Destination)> Renumbers { get; } = [];

        public List<int> Closed { get; } = [];

        public ValueTask InstallAsync(int fd, string? path, int mode, long offset, bool closeOnExec)
        {
            Installed.Add((fd, path, mode, offset, closeOnExec));
            return ValueTask.CompletedTask;
        }

        public ValueTask CloseAsync(int fd)
        {
            Closed.Add(fd);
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
    }
}
