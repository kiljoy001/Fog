using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over <see cref="DescriptorGroupState"/>.</summary>
public sealed class DescriptorGroupGrain : Grain, IDescriptorGroupGrain
{
    private readonly DescriptorGroupState group = new();

    /// <inheritdoc/>
    public Task<DescriptorSlotModel[]> SnapshotAsync()
        => Task.FromResult(group.Snapshot().ToArray());

    /// <inheritdoc/>
    public Task<DescriptorSlotModel> InstallAsync(string handle, bool closeOnExec)
        => Task.FromResult(group.Install(handle, closeOnExec));

    /// <inheritdoc/>
    public Task<DescriptorSlotModel> InstallAtAsync(int fd, string? path, int mode, long offset, bool closeOnExec)
        => Task.FromResult(group.InstallAt(fd, path, mode, offset, closeOnExec));

    /// <inheritdoc/>
    public Task SetOffsetAsync(int fd, long offset)
    {
        group.SetOffset(fd, offset);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task RenumberAsync(int source, int destination)
    {
        group.Renumber(source, destination);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<DescriptorSlotModel?> GetAsync(int fd)
        => Task.FromResult(group.Get(fd));

    /// <inheritdoc/>
    public Task CloseAsync(int fd)
    {
        group.Close(fd);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<int> DuplicateAsync(int fd, int target)
        => Task.FromResult(group.Duplicate(fd, target));
}
