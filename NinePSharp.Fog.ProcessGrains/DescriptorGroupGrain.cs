using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over <see cref="DescriptorGroupState"/>.</summary>
public sealed class DescriptorGroupGrain : Grain, IDescriptorGroupGrain
{
    /// <inheritdoc/>
    public Task<DescriptorSlotModel[]> SnapshotAsync()
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<DescriptorSlotModel> InstallAsync(string handle, bool closeOnExec)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<DescriptorSlotModel?> GetAsync(int fd)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task CloseAsync(int fd)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<int> DuplicateAsync(int fd, int target)
        => throw new NotImplementedException();
}
