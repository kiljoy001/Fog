using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The shared descriptor table of one descriptor group.</summary>
public sealed class DescriptorGroupState
{
    private readonly SortedDictionary<int, DescriptorSlotModel> slots = new();

    /// <summary>Gets a stable snapshot of the current slots.</summary>
    public IReadOnlyList<DescriptorSlotModel> Snapshot()
        => slots.Values.Select(Clone).ToArray();

    /// <summary>Installs a handle in the lowest free slot.</summary>
    public DescriptorSlotModel Install(string handle, bool closeOnExec = false)
    {
        ArgumentNullException.ThrowIfNull(handle);
        int number = NextFree();
        var slot = new DescriptorSlotModel
        {
            Number = number,
            Handle = handle,
            CloseOnExec = closeOnExec,
        };
        slots[number] = slot;
        return slot;
    }

    /// <summary>Installs a handle at a given slot number, replacing any slot there.</summary>
    public DescriptorSlotModel InstallAt(int fd, string? path, int mode, long offset, bool closeOnExec = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fd);
        var slot = new DescriptorSlotModel
        {
            Number = fd,
            Handle = path ?? string.Empty,
            Path = path,
            Mode = mode,
            Offset = offset,
            CloseOnExec = closeOnExec,
        };
        slots[fd] = slot;
        return slot;
    }

    /// <summary>Sets the shared implicit offset of one slot.</summary>
    public void SetOffset(int fd, long offset)
    {
        if (slots.TryGetValue(fd, out DescriptorSlotModel? slot))
        {
            slot.Offset = offset;
        }
    }

    /// <summary>Moves one slot to another number, closing any displaced slot.</summary>
    public void Renumber(int source, int destination)
    {
        if (!slots.Remove(source, out DescriptorSlotModel? slot))
        {
            throw new SyscallException("bad file descriptor");
        }

        slots.Remove(destination, out _);
        slot.Number = destination;
        slots[destination] = slot;
    }

    /// <summary>Gets the slot at a descriptor number, or null.</summary>
    public DescriptorSlotModel? Get(int fd) => slots.GetValueOrDefault(fd);

    /// <summary>Closes one descriptor number.</summary>
    public void Close(int fd) => slots.Remove(fd);

    /// <summary>Duplicates a slot, sharing its handle and offset.</summary>
    public int Duplicate(int fd, int target)
    {
        if (!slots.TryGetValue(fd, out DescriptorSlotModel? source))
        {
            throw new SyscallException("bad file descriptor");
        }

        int number = target >= 0 ? target : NextFree();
        slots[number] = new DescriptorSlotModel
        {
            Number = number,
            Handle = source.Handle,
            Path = source.Path,
            Mode = source.Mode,
            Offset = source.Offset,
        };
        return number;
    }

    private static DescriptorSlotModel Clone(DescriptorSlotModel slot) => new()
    {
        Number = slot.Number,
        Handle = slot.Handle,
        Path = slot.Path,
        Mode = slot.Mode,
        CloseOnExec = slot.CloseOnExec,
        Offset = slot.Offset,
    };

    private int NextFree()
    {
        for (int fd = 0; fd <= slots.Count; fd++)
        {
            if (!slots.ContainsKey(fd))
            {
                return fd;
            }
        }

        // Stryker disable once all : a table of n slots always has a free number in 0..n
        throw new InvalidOperationException("no free descriptor");
    }
}
