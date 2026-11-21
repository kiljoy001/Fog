using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace NinePSharp.Fog.Commands;

// hellatablet's sc2.c: a secstore2 file, one blob of a 96-byte header, the owner and the name,
// the file's XChaCha20-Poly1305 ciphertext and tag, and the BLAKE2b-256 of all before it. The
// header, owner and name are the associated data. The key is BLAKE2b-256 of the context and
// Argon2id of the password, the context "secstore2 file".
public static class Sc2
{
    public const int Version = 2;
    public const int Kdfargon2id = 1;
    public const int Aeadxchacha = 1;
    public const int Hdrlen = 96;
    public const int Saltlen = 16;
    public const int Noncelen = 24;
    public const int Keylen = 32;
    public const int Taglen = 16;
    public const int Diglen = 32;
    public const int Ownermax = 64;
    public const int Namemax = 255;
    public const uint Minkib = 65536;
    public const uint Maxkib = 262144;
    public const uint Deft = 3;
    public const uint Defm = 262144;
    public const uint Defp = 1;
    public const int Maxpt = 8 * 1024 * 1024;
    public const int Maxfile = Maxpt + 4096;

    private static readonly byte[] Magic = "SC2\0"u8.ToArray();
    private static readonly byte[] Kdfctx = "secstore2 file"u8.ToArray();

    // Where a key comes from in what a test runs, so Argon2id need not; null elsewhere.
    public static AsyncLocal<Action<Sc2head, ReadOnlyMemory<byte>, Memory<byte>>?> Kdf { get; } = new();

    public static Sc2head Init(string owner, string name) => new() { Owner = owner, Name = name };

    public static string? Parse(ReadOnlySpan<byte> blob, out Sc2head h)
    {
        h = new Sc2head();
        if (blob.Length < Hdrlen + Taglen + Diglen)
        {
            return "file too short";
        }

        if (!blob[..4].SequenceEqual(Magic))
        {
            return "not a secstore2 file";
        }

        if (blob[4] != Version)
        {
            return "unsupported secstore2 version";
        }

        if (blob[5] != Kdfargon2id || blob[6] != Aeadxchacha || blob[7] != 0)
        {
            return "unsupported secstore2 algorithms";
        }

        h.T = Get32(blob, 8);
        h.M = Get32(blob, 12);
        h.P = Get32(blob, 16);
        uint keylen = Get32(blob, 20);
        blob.Slice(24, Saltlen).CopyTo(h.Salt);
        blob.Slice(40, Noncelen).CopyTo(h.Nonce);
        h.Ptxlen = Get32(blob, 64);
        h.Epoch = Get32(blob, 68);
        h.Rev = Get32(blob, 72);
        uint ownerlen = Get32(blob, 76);
        uint namelen = Get32(blob, 80);
        if (keylen != Keylen)
        {
            return "unsupported key length";
        }

        if (ownerlen > Ownermax || namelen > Namemax)
        {
            return "owner or name too long";
        }

        if (h.Ptxlen > Maxpt)
        {
            return "plaintext too large";
        }

        if ((long)Hdrlen + ownerlen + namelen + h.Ptxlen + Taglen + Diglen != blob.Length)
        {
            return "length mismatch (truncated or padded)";
        }

        h.Owner = Encoding.UTF8.GetString(blob.Slice(Hdrlen, (int)ownerlen));
        h.Name = Encoding.UTF8.GetString(blob.Slice(Hdrlen + (int)ownerlen, (int)namelen));
        return null;
    }

    // The key a header's KDF parameters and salt give the password, refusing parameters below
    // the floor, above the ceiling, or that Argon2id cannot run with, before any work.
    public static string? Derive(Sc2head h, ReadOnlySpan<byte> pass, Span<byte> key)
    {
        if (h.M < Minkib)
        {
            return "KDF below the minimum work factor";
        }

        if (h.M > Maxkib)
        {
            return "KDF above the maximum work factor";
        }

        // sc2.c also refuses m under 8 KiB a lane, which the floor of 64 MiB never allows with
        // at most 16 lanes.
        if (h.T < 1 || h.T > 64 || h.P < 1 || h.P > 16)
        {
            return "invalid KDF parameters";
        }

        byte[] master = new byte[32];
        if (Kdf.Value is { } kdf)
        {
            kdf(h, pass.ToArray(), master);
        }
        else
        {
            Argon2.Argon2id(master, pass, h.Salt, h.M, h.T, h.P);
        }

        byte[] msg = [.. Kdfctx, .. master];
        Blake2b.Hash(Keylen, msg).CopyTo(key);

        // Stryker disable all : the master key is wiped so no copy of it outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(master);
        CryptographicOperations.ZeroMemory(msg);

        // Stryker restore all
        return null;
    }

    public static bool SameKdf(Sc2head a, Sc2head b)
        => a.T == b.T && a.M == b.M && a.P == b.P && a.Salt.AsSpan().SequenceEqual(b.Salt);

    public static string? SealKey(Sc2head h, ReadOnlySpan<byte> key, ReadOnlySpan<byte> pt, out byte[] blob)
    {
        blob = [];
        byte[] owner = Encoding.UTF8.GetBytes(h.Owner);
        byte[] name = Encoding.UTF8.GetBytes(h.Name);
        if (owner.Length > Ownermax || name.Length > Namemax)
        {
            return "owner or name too long";
        }

        if (pt.Length > Maxpt)
        {
            return "plaintext too large";
        }

        int aadlen = Hdrlen + owner.Length + name.Length;
        byte[] buf = new byte[aadlen + pt.Length + Taglen + Diglen];
        Magic.CopyTo(buf, 0);
        buf[4] = Version;
        buf[5] = Kdfargon2id;
        buf[6] = Aeadxchacha;
        Put32(buf, 8, h.T);
        Put32(buf, 12, h.M);
        Put32(buf, 16, h.P);
        Put32(buf, 20, Keylen);
        h.Salt.CopyTo(buf, 24);
        h.Nonce.CopyTo(buf, 40);
        Put32(buf, 64, (uint)pt.Length);
        Put32(buf, 68, h.Epoch);
        Put32(buf, 72, h.Rev);
        Put32(buf, 76, (uint)owner.Length);
        Put32(buf, 80, (uint)name.Length);
        owner.CopyTo(buf, Hdrlen);
        name.CopyTo(buf, Hdrlen + owner.Length);
        Span<byte> b = buf;
        Aead.Lock(b.Slice(aadlen, pt.Length), b.Slice(aadlen + pt.Length, Taglen), key, h.Nonce, b[..aadlen], pt);
        Digest(b[..^Diglen]).CopyTo(b[^Diglen..]);
        blob = buf;
        return null;
    }

    public static string? Seal(Sc2head h, ReadOnlySpan<byte> pass, ReadOnlySpan<byte> pt, out byte[] blob)
    {
        blob = [];
        byte[] key = new byte[Keylen];
        string? why = Derive(h, pass, key) ?? SealKey(h, key, pt, out blob);

        // Stryker disable once Statement : the key is wiped so no copy of it outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(key);
        return why;
    }

    // Opens a blob whose header the caller has parsed into h, with the key derived from it. The
    // digest is checked, in constant time, before the tag.
    public static string? OpenKey(ReadOnlySpan<byte> blob, Sc2head h, ReadOnlySpan<byte> key, out byte[] pt)
    {
        pt = [];
        if (!CryptographicOperations.FixedTimeEquals(Digest(blob[..^Diglen]), blob[^Diglen..]))
        {
            return "corrupt file (digest mismatch)";
        }

        int aadlen = blob.Length - Diglen - Taglen - (int)h.Ptxlen;
        byte[] buf = new byte[h.Ptxlen];
        if (!Aead.Unlock(buf, blob.Slice(aadlen + (int)h.Ptxlen, Taglen), key, h.Nonce, blob[..aadlen], blob.Slice(aadlen, (int)h.Ptxlen)))
        {
            return "wrong password or corrupt file";
        }

        pt = buf;
        return null;
    }

    public static string? Open(ReadOnlySpan<byte> blob, ReadOnlySpan<byte> pass, out byte[] pt, out Sc2head h)
    {
        pt = [];
        string? why = Parse(blob, out h);
        if (why is not null)
        {
            return why;
        }

        byte[] key = new byte[Keylen];
        why = Derive(h, pass, key) ?? OpenKey(blob, h, key, out pt);

        // Stryker disable once Statement : the key is wiped so no copy of it outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(key);
        return why;
    }

    public static byte[] Digest(ReadOnlySpan<byte> blob) => Blake2b.Hash(Diglen, blob);

    private static uint Get32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);

    private static void Put32(byte[] b, int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
}
