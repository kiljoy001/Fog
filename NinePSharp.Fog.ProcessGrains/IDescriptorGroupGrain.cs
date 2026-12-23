using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable descriptor group shared by processes that did not pass RFFDG.</summary>
public interface IDescriptorGroupGrain : IGrainWithStringKey
{
    /// <summary>Gets a stable snapshot of the current slots.</summary>
    Task<DescriptorSlotModel[]> SnapshotAsync();

    /// <summary>Installs a handle in the lowest free slot.</summary>
    Task<DescriptorSlotModel> InstallAsync(string handle, bool closeOnExec);

    /// <summary>Installs a handle at a given slot number, replacing any slot there.</summary>
    Task<DescriptorSlotModel> InstallAtAsync(int fd, string? path, int mode, long offset, bool closeOnExec);

    /// <summary>Sets the shared implicit offset of one slot.</summary>
    Task SetOffsetAsync(int fd, long offset);

    /// <summary>Moves one slot to another number.</summary>
    Task RenumberAsync(int source, int destination);

    /// <summary>Gets the slot at a descriptor number, or null.</summary>
    Task<DescriptorSlotModel?> GetAsync(int fd);

    /// <summary>Closes one descriptor number.</summary>
    Task CloseAsync(int fd);

    /// <summary>Duplicates a slot, sharing its handle and offset.</summary>
    Task<int> DuplicateAsync(int fd, int target);
}
