namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The shared descriptor table of one descriptor group.</summary>
public sealed class DescriptorGroupState
{
    /// <summary>Gets a stable snapshot of the current slots.</summary>
    public IReadOnlyList<DescriptorSlotModel> Snapshot()
        => throw new NotImplementedException();

    /// <summary>Installs a handle in the lowest free slot.</summary>
    public DescriptorSlotModel Install(string handle, bool closeOnExec = false)
        => throw new NotImplementedException();

    /// <summary>Gets the slot at a descriptor number, or null.</summary>
    public DescriptorSlotModel? Get(int fd)
        => throw new NotImplementedException();

    /// <summary>Closes one descriptor number.</summary>
    public void Close(int fd)
        => throw new NotImplementedException();

    /// <summary>Duplicates a slot, sharing its handle and offset.</summary>
    public int Duplicate(int fd, int target)
        => throw new NotImplementedException();
}
