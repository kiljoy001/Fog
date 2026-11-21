namespace NinePSharp.Fog.Commands;

// A secstore2 file's header: hellatablet's Sc2Head.
public sealed class Sc2head
{
    public uint T { get; set; } = Sc2.Deft;

    public uint M { get; set; } = Sc2.Defm;

    public uint P { get; set; } = Sc2.Defp;

    public byte[] Salt { get; set; } = new byte[Sc2.Saltlen];

    public byte[] Nonce { get; set; } = new byte[Sc2.Noncelen];

    public uint Ptxlen { get; set; }

    public uint Epoch { get; set; } = 1;

    public uint Rev { get; set; } = 1;

    public string Owner { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public Sc2head Clone()
    {
        var h = (Sc2head)MemberwiseClone();
        h.Salt = (byte[])Salt.Clone();
        h.Nonce = (byte[])Nonce.Clone();
        return h;
    }
}
