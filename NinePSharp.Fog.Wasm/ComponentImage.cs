using System.Text;

namespace NinePSharp.Fog.Wasm;

internal sealed record ComponentImage(IReadOnlyList<ComponentSection> Sections, IReadOnlyList<byte[]> CoreModules)
{
    public IEnumerable<string> Names => Sections.SelectMany(section => Text(section.Payload));

    private static IEnumerable<string> Text(byte[] payload)
    {
        var text = new StringBuilder();
        foreach (byte value in payload)
        {
            if (value is >= 0x20 and <= 0x7e)
            {
                text.Append((char)value);
            }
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
