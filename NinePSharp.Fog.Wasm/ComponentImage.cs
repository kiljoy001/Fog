using System.Buffers.Binary;
using System.Text;

namespace NinePSharp.Fog.Wasm;

internal sealed record ComponentImage(IReadOnlyList<ComponentSection> Sections, IReadOnlyList<byte[]> CoreModules)
{
    public IEnumerable<string> Names => Sections.SelectMany(section => Text(section.Payload));

    // The private subset of the component binary used by the fixture builder: a core instance names
    // its module by index, and a core-export alias names an instance and export. C2's linker reads
    // these before the full component type graph lands.
    public IReadOnlyList<uint> Instances
        => [.. Sections.Where(section => section.Id == 2).Select(section => UInt32(section.Payload, 0))];

    public IReadOnlyList<(uint Instance, string Name)> Aliases
        => [.. Sections.Where(section => section.Id == 6).Select(Alias)];

    private static (uint Instance, string Name) Alias(ComponentSection section)
    {
        uint instance = UInt32(section.Payload, 0);
        int at = 4;
        if (at + 2 > section.Payload.Length)
        {
            throw new ComponentException();
        }

        int length = BinaryPrimitives.ReadUInt16LittleEndian(section.Payload.AsSpan(at));
        at += 2;
        if (at + length > section.Payload.Length)
        {
            throw new ComponentException();
        }

        return (instance, Encoding.UTF8.GetString(section.Payload, at, length));
    }

    private static uint UInt32(byte[] payload, int at)
        => at + 4 <= payload.Length ? BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(at)) : throw new ComponentException();

    private static IEnumerable<string> Text(byte[] payload)
    {
        var text = new StringBuilder();
        foreach (byte value in payload)
        {
            if (value is >= 0x20 and <= 0x7e)
            {
                text.Append((char)value);
            }

            // Stryker disable once Equality : when the text is empty this branch only clears the already-empty builder, so no yielded name differs
            else if (text.Length > 0)
            {
                if (text.Length >= 4)
                {
                    yield return text.ToString();
                }

                text.Clear();
            }
        }

        if (text.Length >= 4)
        {
            yield return text.ToString();
        }
    }
}
