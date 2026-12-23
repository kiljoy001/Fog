using System.Buffers.Binary;
using System.Text;
using WebAssembly.Runtime;

namespace NinePSharp.Fog.Wasm;

// The canonical ABI's memory side: a guest pointer is an unsigned offset into the current linear
// memory, and every string or list is copied through the component's realloc. The record and
// variant layouts here are the fixture layouts for the first slices, not the final component type
// layout.
internal sealed class CanonicalMemory(UnmanagedMemory memory)
{
    public delegate int Realloc(int oldPointer, int oldSize, int align, int newSize);

    public int LowerString(string value, Realloc realloc)
    {
        byte[] bytes = CanonicalAbi.LowerString(value);
        int pointer = Allocate(realloc, bytes.Length, 1);
        Write(pointer, bytes);
        return pointer;
    }

    public string LiftString(int pointer, int length)
    {
        // Stryker disable once Statement : Read repeats the same check
        Check(pointer, length);
        return CanonicalAbi.LiftString(Read(pointer, length));
    }

    public int LowerList(ReadOnlySpan<byte> value, Realloc realloc)
    {
        byte[] bytes = CanonicalAbi.LowerList(value);
        int pointer = Allocate(realloc, bytes.Length, 1);
        Write(pointer, bytes);
        return pointer;
    }

    public byte[] LiftList(int pointer, int length)
    {
        // Stryker disable once Statement : Read repeats the same check
        Check(pointer, length);
        return CanonicalAbi.LiftList(Read(pointer, length));
    }

    // list<string>: an array of (pointer, length) pairs. This is the shape of the WASI
    // environment and argument lists.
    public (int Pointer, int Length) LowerStringList(IReadOnlyList<string> values, Realloc realloc)
    {
        int pointer = Allocate(realloc, values.Count * 8, 4);
        Span<byte> elements = new byte[values.Count * 8];
        for (int i = 0; i < values.Count; i++)
        {
            int text = LowerString(values[i], realloc);
            BinaryPrimitives.WriteInt32LittleEndian(elements[(i * 8)..], text);
            BinaryPrimitives.WriteInt32LittleEndian(elements[((i * 8) + 4)..], Encoding.UTF8.GetByteCount(values[i]));
        }

        Write(pointer, elements);
        return (pointer, values.Count);
    }

    public string[] LiftStringList(int pointer, int length)
    {
        // Stryker disable once Arithmetic, Statement : Read repeats the same check with the same length
        Check(pointer, length * 8);
        ReadOnlySpan<byte> elements = Read(pointer, length * 8);
        var values = new string[length];
        for (int i = 0; i < length; i++)
        {
            int text = BinaryPrimitives.ReadInt32LittleEndian(elements[(i * 8)..]);
            int textLength = BinaryPrimitives.ReadInt32LittleEndian(elements[((i * 8) + 4)..]);
            values[i] = LiftString(text, textLength);
        }

        return values;
    }

    // list<tuple<string, string>>: the WASI environment shape, an array of two strings per element.
    public (int Pointer, int Length) LowerStringPairList(IReadOnlyList<(string Key, string Value)> values, Realloc realloc)
    {
        int pointer = Allocate(realloc, values.Count * 16, 4);
        Span<byte> elements = new byte[values.Count * 16];
        for (int i = 0; i < values.Count; i++)
        {
            int key = LowerString(values[i].Key, realloc);
            int value = LowerString(values[i].Value, realloc);
            int at = i * 16;
            BinaryPrimitives.WriteInt32LittleEndian(elements[at..], key);
            BinaryPrimitives.WriteInt32LittleEndian(elements[(at + 4)..], Encoding.UTF8.GetByteCount(values[i].Key));
            BinaryPrimitives.WriteInt32LittleEndian(elements[(at + 8)..], value);
            BinaryPrimitives.WriteInt32LittleEndian(elements[(at + 12)..], Encoding.UTF8.GetByteCount(values[i].Value));
        }

        Write(pointer, elements);
        return (pointer, values.Count);
    }

    public (string Key, string Value)[] LiftStringPairList(int pointer, int length)
    {
        // Stryker disable once Arithmetic, Statement : Read repeats the same check with the same length
        Check(pointer, length * 16);
        ReadOnlySpan<byte> elements = Read(pointer, length * 16);
        var values = new (string, string)[length];
        for (int i = 0; i < length; i++)
        {
            int at = i * 16;
            int key = BinaryPrimitives.ReadInt32LittleEndian(elements[at..]);
            int keyLength = BinaryPrimitives.ReadInt32LittleEndian(elements[(at + 4)..]);
            int value = BinaryPrimitives.ReadInt32LittleEndian(elements[(at + 8)..]);
            int valueLength = BinaryPrimitives.ReadInt32LittleEndian(elements[(at + 12)..]);
            values[i] = (LiftString(key, keyLength), LiftString(value, valueLength));
        }

        return values;
    }

    // record { number: i32, text: string, bytes: list<u8> } in the fixture layout.
    public int LowerRecord(CanonicalRecord value, Realloc realloc)
    {
        int pointer = Allocate(realloc, 20, 4);
        int text = LowerString(value.Text, realloc);
        int bytes = LowerList(value.Bytes, realloc);
        Span<byte> record = new byte[20];
        BinaryPrimitives.WriteInt32LittleEndian(record, value.Number);
        BinaryPrimitives.WriteInt32LittleEndian(record[4..], text);
        BinaryPrimitives.WriteInt32LittleEndian(record[8..], Encoding.UTF8.GetByteCount(value.Text));
        BinaryPrimitives.WriteInt32LittleEndian(record[12..], bytes);
        BinaryPrimitives.WriteInt32LittleEndian(record[16..], value.Bytes.Length);
        Write(pointer, record);
        return pointer;
    }

    public CanonicalRecord LiftRecord(int pointer)
    {
        // Stryker disable once Statement : Read repeats the same check
        Check(pointer, 20);
        ReadOnlySpan<byte> record = Read(pointer, 20);
        int number = BinaryPrimitives.ReadInt32LittleEndian(record);
        int text = BinaryPrimitives.ReadInt32LittleEndian(record[4..]);
        int textLength = BinaryPrimitives.ReadInt32LittleEndian(record[8..]);
        int bytes = BinaryPrimitives.ReadInt32LittleEndian(record[12..]);
        int bytesLength = BinaryPrimitives.ReadInt32LittleEndian(record[16..]);
        return new CanonicalRecord(number, LiftString(text, textLength), LiftList(bytes, bytesLength));
    }

    // variant { ok(string), err(string) } in the fixture layout: tag, pointer, length.
    public int LowerVariant(CanonicalVariant value, Realloc realloc)
    {
        if (value.Tag is not (0 or 1))
        {
            throw new FormatException("bad variant tag");
        }

        int pointer = Allocate(realloc, 12, 4);
        int text = LowerString(value.Value, realloc);
        Span<byte> variant = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(variant, value.Tag);
        BinaryPrimitives.WriteInt32LittleEndian(variant[4..], text);
        BinaryPrimitives.WriteInt32LittleEndian(variant[8..], Encoding.UTF8.GetByteCount(value.Value));
        Write(pointer, variant);
        return pointer;
    }

    public CanonicalVariant LiftVariant(int pointer)
    {
        // Stryker disable once Statement : Read repeats the same check
        Check(pointer, 12);
        ReadOnlySpan<byte> variant = Read(pointer, 12);
        int tag = BinaryPrimitives.ReadInt32LittleEndian(variant);
        if (tag is not (0 or 1))
        {
            throw new FormatException("bad variant tag");
        }

        int text = BinaryPrimitives.ReadInt32LittleEndian(variant[4..]);
        int length = BinaryPrimitives.ReadInt32LittleEndian(variant[8..]);
        return new CanonicalVariant(tag, LiftString(text, length));
    }

    private int Allocate(Realloc realloc, int size, int align)
    {
        int pointer = realloc(0, 0, align, size);
        if (pointer < 0 || (ulong)(uint)pointer + (uint)size > memory.Size)
        {
            throw new FormatException("realloc returned an invalid pointer");
        }

        return pointer;
    }

    private void Write(int pointer, ReadOnlySpan<byte> bytes)
    {
        // Stryker disable once Statement : Allocate has checked the same range for everything that writes
        Check(pointer, bytes.Length);
        unsafe
        {
            bytes.CopyTo(new Span<byte>((byte*)memory.Start + pointer, bytes.Length));
        }
    }

    private byte[] Read(int pointer, int length)
    {
        // Stryker disable once Statement : every caller has checked the same range
        Check(pointer, length);
        unsafe
        {
            return new ReadOnlySpan<byte>((byte*)memory.Start + pointer, length).ToArray();
        }
    }

    private void Check(int pointer, int length)
    {
        // Stryker disable once Logical : a negative pointer or length wraps to an offset past memory, so the sum refuses it either way
        if (pointer < 0 || length < 0 || (ulong)(uint)pointer + (uint)length > memory.Size)
        {
            throw new FormatException("guest range is outside memory");
        }
    }
}
