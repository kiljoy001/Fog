namespace NinePSharp.Fog.Kernel;

/// <summary>
/// Mirrors one process's descriptor table into its shared descriptor group, and restores the table
/// on another activation.
/// </summary>
public interface IDescriptorGroupSink
{
    /// <summary>Records one open descriptor.</summary>
    ValueTask InstallAsync(int fd, string? path, int mode, long offset, bool closeOnExec);

    /// <summary>Records a close.</summary>
    ValueTask CloseAsync(int fd);

    /// <summary>Records a duplicate.</summary>
    ValueTask DuplicateAsync(int source, int destination);

    /// <summary>Records a renumber.</summary>
    ValueTask RenumberAsync(int source, int destination);

    /// <summary>Records the shared implicit offset.</summary>
    ValueTask OffsetAsync(int fd, long offset);

    /// <summary>Reads the shared slots for a new activation.</summary>
    ValueTask<IReadOnlyList<DescriptorSlotInfo>> SnapshotAsync();
}
