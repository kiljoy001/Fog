using NinePSharp.Fog.Kernel;
using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Mirrors one activation's descriptors into its durable descriptor group.</summary>
public sealed class GrainDescriptorSink : IDescriptorGroupSink
{
    private readonly IGrainFactory grains;
    private readonly string groupId;

    /// <summary>Creates a sink for one descriptor group.</summary>
    public GrainDescriptorSink(IGrainFactory grains, string groupId)
    {
        this.grains = grains ?? throw new ArgumentNullException(nameof(grains));
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        this.groupId = groupId;
    }

    private IDescriptorGroupGrain Group => grains.GetGrain<IDescriptorGroupGrain>(groupId);

    /// <inheritdoc/>
    public async ValueTask InstallAsync(int fd, string? path, int mode, long offset, bool closeOnExec)
        => await Group.InstallAtAsync(fd, path, mode, offset, closeOnExec);

    /// <inheritdoc/>
    public async ValueTask CloseAsync(int fd) => await Group.CloseAsync(fd);

    /// <inheritdoc/>
    public async ValueTask DuplicateAsync(int source, int destination)
        => await Group.DuplicateAsync(source, destination);

    /// <inheritdoc/>
    public async ValueTask RenumberAsync(int source, int destination)
        => await Group.RenumberAsync(source, destination);

    /// <inheritdoc/>
    public async ValueTask OffsetAsync(int fd, long offset) => await Group.SetOffsetAsync(fd, offset);

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<DescriptorSlotInfo>> SnapshotAsync()
        => (await Group.SnapshotAsync())
            .Select(slot => new DescriptorSlotInfo(slot.Number, slot.Path, slot.Mode, slot.Offset, slot.CloseOnExec))
            .ToArray();
}
