using System.Globalization;
using System.Text;
using NinePSharp.Messages;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Kernel;

/// <summary>Stat records for the kernel's devices, and wstat updates handed to the device that owns the file.</summary>
internal sealed class KernelFileStats(ProcessDevices devices) : IFileStatOperations
{
    public async ValueTask<ReadOnlyMemory<byte>> StatAsync(ResourceHandle resource, uint count, CancellationToken cancellationToken)
        => Bound(Encode(ToStat(await devices.StatAsync(resource, cancellationToken))), count);

    public async ValueTask<ReadOnlyMemory<byte>> StatAsync(ResourceOpenHandle handle, uint count, CancellationToken cancellationToken)
        => Bound(Encode(ToStat(await devices.StatOpenAsync(handle, cancellationToken))), count);

    // devdir's type and dev, which a directory read's records carry as a stat's do.
    public (ushort Type, uint Device) DeviceOf(ResourceHandle resource) => Device(resource);

    public ValueTask<uint> WStatAsync(ResourceHandle resource, ReadOnlyMemory<byte> stat, ResourceOperationContext context, CancellationToken cancellationToken)
        => devices.WStatAsync(resource, Decode(stat), context, cancellationToken);

    public ValueTask<uint> WStatAsync(ResourceOpenHandle handle, ReadOnlyMemory<byte> stat, ResourceOperationContext context, CancellationToken cancellationToken)
        => devices.WStatOpenAsync(handle, Decode(stat), context, cancellationToken);

    // devdir: the type is the device's letter and dev its number, from a device named # and the
    // letter, then the number if it has one.
    internal static Stat ToStat(ResourceStat stat)
    {
        int size = 49 + new[] { stat.Name, stat.User, stat.Group, stat.LastModifier }.Sum(Encoding.UTF8.GetByteCount);
        (char type, uint dev) = Device(stat.Resource);
        return new Stat((ushort)size, type, dev, stat.Resource.Qid, stat.Mode, stat.AccessTime, stat.ModificationTime, stat.Length, stat.Name, stat.User, stat.Group, stat.LastModifier);
    }

    // The device's letter and number, from a device named # and the letter, then the number if it
    // has one. A grain provider names its device after its grain, so it has no number.
    internal static (char Type, uint Dev) Device(ResourceHandle resource)
    {
        string device = resource.Identity.Device;

        // Stryker disable once Block : ResourceIdentity rejects an empty device, so the fallback only keeps a default for an uninitialized record
        if (device.Length == 0)
        {
            return ('?', 0);
        }

        if (device[0] != '#')
        {
            return (device[0], 0);
        }

        // Stryker disable once Equality : a device named only "#x" has no number to parse, and the empty rest gives 0 either way
        return (device[1], device.Length > 2 && uint.TryParse(device[2..], NumberStyles.None, CultureInfo.InvariantCulture, out uint number) ? number : 0);
    }

    internal static byte[] Encode(Stat stat)
    {
        byte[] record = new byte[stat.Size];
        int offset = 0;
        stat.WriteTo(record, ref offset);
        return record;
    }

    // A buffer too small for the record gets its two-byte size, as stat(5) says.
    internal static ReadOnlyMemory<byte> Bound(byte[] record, uint count) => record.Length <= count ? record : record.AsMemory(0, 2);

    private static ResourceWStat Decode(ReadOnlyMemory<byte> record)
    {
        int offset = 0;
        var stat = new Stat(record.Span, ref offset);
        return new ResourceWStat(stat.Type, stat.Dev, stat.Qid, stat.Mode, stat.Atime, stat.Mtime, stat.Length, stat.Name, stat.Uid, stat.Gid, stat.Muid, (uint)record.Length);
    }
}
