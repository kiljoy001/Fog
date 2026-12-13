using System.Buffers.Binary;
using System.Text;

namespace NinePSharp.Fog.Wasm.Tests.Support;

// A minimal component carrying one core module and exporting wasi:cli/run. It is enough to prove
// core linking and the run entry until the full component-model linker lands.
public static class ComponentFixture
{
    public static byte[] WithCore(byte[] core, string run = "wasi:cli/run@0.2.12")
        => WithCores([core], run);

    public static byte[] WithCores(byte[][] cores, string run = "wasi:cli/run@0.2.12", bool alias = true)
    {
        var component = new MemoryStream();
        component.Write([0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00]);
        foreach (byte[] core in cores)
        {
            component.Write(Section(1, core));
        }

        if (alias && cores.Length > 1)
        {
            component.Write(Section(2, [0, 0, 0, 0]));
            component.Write(Section(6, [0, 0, 0, 0, 3, 0, (byte)'a', (byte)'d', (byte)'d']));
        }

        component.Write(Section(11, Strings(run)));
        return component.ToArray();
    }

    private static byte[] Section(byte id, byte[] payload)
    {
        var section = new MemoryStream();
        section.WriteByte(id);
        WriteLeb(section, (uint)payload.Length);
        section.Write(payload);
        return section.ToArray();
    }

    private static byte[] Strings(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        var data = new MemoryStream();
        Span<byte> length = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(length, (ushort)bytes.Length);
        data.Write(length);
        data.Write(bytes);
        return data.ToArray();
    }

    private static void WriteLeb(Stream stream, uint value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }

        stream.WriteByte((byte)value);
    }
}
