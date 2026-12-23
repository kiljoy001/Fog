using System.Text;
using DisVM;
using NinePSharp.Constants;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Dis;

// Sys->Dir in the two Dis ABIs, from purgatorio's libinterp/runt.h (64 bytes, 32-bit words) and
// purgatorio-64's (104 bytes, 64-bit words). The four strings are heap handles; every other field
// is an ABI-sized word, and the big fields are 8 bytes in both. The layout is the VM's, not the
// module's, so both are derived from the layout's word size.
internal static class DisDir
{
    public static int Size(WordLayout layout)
    {
        int w = layout.WordBytes;
        int length = ((9 * w) + 8 + 7) & ~7;
        return length + 8 + (2 * w);
    }

    // A (int, Dir) return or argument tuple's Dir, which is 8-aligned after the first word.
    public static int Offset(WordLayout layout, int tupleOffset) => Align(tupleOffset + layout.WordBytes);

    public static int Align(int offset) => (offset + 7) & ~7;

    // A big argument starts 8-aligned after the words before it, as runtimes' _pad44 before LONG
    // off and _pad36 before seek's do; the words after it follow at bigOffset + 8.
    public static int BigArgumentOffset(WordLayout layout, int argumentOffset) => Align(argumentOffset);

    public static void Write(DisVm vm, Span<byte> buffer, int at, Fields d)
    {
        int w = vm.Layout.WordBytes;
        int qid = at + (4 * w);
        int mode = qid + 8 + (2 * w);
        int atime = mode + w;
        int mtime = atime + w;
        int length = (mtime + w + 7) & ~7;
        int type = length + 8;
        int dev = type + w;

        vm.Layout.WriteHandle(buffer, at, vm.Heap.NewString(d.Name).Handle);
        vm.Layout.WriteHandle(buffer, at + w, vm.Heap.NewString(d.Uid).Handle);
        vm.Layout.WriteHandle(buffer, at + (2 * w), vm.Heap.NewString(d.Gid).Handle);
        vm.Layout.WriteHandle(buffer, at + (3 * w), vm.Heap.NewString(d.Muid).Handle);
        vm.Layout.WriteBig(buffer, qid, unchecked((long)d.QidPath));
        vm.Layout.WriteWord(buffer, qid + 8, unchecked((int)d.QidVersion));
        vm.Layout.WriteWord(buffer, qid + 8 + w, unchecked((int)d.QidType));
        vm.Layout.WriteWord(buffer, mode, unchecked((int)d.Mode));
        vm.Layout.WriteWord(buffer, atime, unchecked((int)d.Atime));
        vm.Layout.WriteWord(buffer, mtime, unchecked((int)d.Mtime));
        vm.Layout.WriteBig(buffer, length, unchecked((long)d.Length));
        vm.Layout.WriteWord(buffer, type, unchecked((int)d.Type));
        vm.Layout.WriteWord(buffer, dev, unchecked((int)d.Dev));
    }

    public static Fields Read(DisVm vm, ReadOnlySpan<byte> data, int at)
    {
        int w = vm.Layout.WordBytes;
        int qid = at + (4 * w);
        int mode = qid + 8 + (2 * w);
        int atime = mode + w;
        int mtime = atime + w;
        int length = (mtime + w + 7) & ~7;
        int type = length + 8;
        int dev = type + w;

        return new Fields(
            String(vm, data, at),
            String(vm, data, at + w),
            String(vm, data, at + (2 * w)),
            String(vm, data, at + (3 * w)),
            unchecked((ulong)vm.Layout.ReadBig(data, qid)),
            unchecked((uint)vm.Layout.ReadWord(data, qid + 8)),
            unchecked((uint)vm.Layout.ReadWord(data, qid + 8 + w)),
            unchecked((uint)vm.Layout.ReadWord(data, mode)),
            unchecked((uint)vm.Layout.ReadWord(data, atime)),
            unchecked((uint)vm.Layout.ReadWord(data, mtime)),
            unchecked((ulong)vm.Layout.ReadBig(data, length)),
            unchecked((uint)vm.Layout.ReadWord(data, type)),
            unchecked((uint)vm.Layout.ReadWord(data, dev)));
    }

    // zerodir: nil strings and zero numbers, as Sys->zerodir is, and as inferno.c does not leave a
    // failed stat's tuple.
    public static void WriteNull(DisVm vm, Span<byte> buffer, int at)
    {
        buffer.Slice(at, Size(vm.Layout)).Clear();
        for (int i = 0; i < 4; i++)
        {
            vm.Layout.WriteHandle(buffer, at + (i * vm.Layout.WordBytes), -1);
        }
    }

    public static Fields Of(Stat stat)
        => new(stat.Name, stat.Uid, stat.Gid, stat.Muid, stat.Qid.Path, stat.Qid.Version, (uint)stat.Qid.Type, stat.Mode, stat.Atime, stat.Mtime, stat.Length, stat.Type, stat.Dev);

    public static Stat ToStat(Fields d)
    {
        int size = 49 + new[] { d.Name, d.Uid, d.Gid, d.Muid }.Sum(Encoding.UTF8.GetByteCount);
        return new Stat(
            (ushort)size,
            (ushort)d.Type,
            d.Dev,
            new Qid((QidType)d.QidType, d.QidVersion, d.QidPath),
            d.Mode,
            d.Atime,
            d.Mtime,
            d.Length,
            d.Name,
            d.Uid,
            d.Gid,
            d.Muid);
    }

    private static string String(DisVm vm, ReadOnlySpan<byte> data, int at)
        => vm.Heap.Resolve(vm.Layout.ReadHandle(data, at)) is DisString text ? text.ToString() : string.Empty;

    internal sealed record Fields(
        string Name,
        string Uid,
        string Gid,
        string Muid,
        ulong QidPath,
        uint QidVersion,
        uint QidType,
        uint Mode,
        uint Atime,
        uint Mtime,
        ulong Length,
        uint Type,
        uint Dev);
}
