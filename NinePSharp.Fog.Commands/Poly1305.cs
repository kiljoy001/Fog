using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Commands;

// Monocypher 4.0.2's Poly1305: crypto_poly1305_init, crypto_poly1305_update and
// crypto_poly1305_final, with poly_blocks' arithmetic in 32-bit limbs. The message is buffered a
// byte at a time; the blocks processed are the same.
public sealed class Poly1305
{
    public const int Keysize = 32;
    public const int Macsize = 16;

    private readonly uint[] r = new uint[4];
    private readonly uint[] pad = new uint[4];
    private readonly uint[] h = new uint[5];
    private readonly byte[] c = new byte[16];
    private int cidx;

    public Poly1305(ReadOnlySpan<byte> key)
    {
        for (int i = 0; i < 4; i++)
        {
            r[i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(4 * i)..]);
            pad[i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(16 + (4 * i))..]);
        }

        // r is clamped: the top four bits of each word, and the bottom two of the last three.
        r[0] &= 0x0fffffff;
        r[1] &= 0x0ffffffc;
        r[2] &= 0x0ffffffc;
        r[3] &= 0x0ffffffc;
    }

    public static void Mac(Span<byte> mac, ReadOnlySpan<byte> message, ReadOnlySpan<byte> key)
    {
        var p = new Poly1305(key);
        p.Update(message);
        p.Final(mac);
    }

    public void Update(ReadOnlySpan<byte> message)
    {
        foreach (byte b in message)
        {
            c[cidx++] = b;
            if (cidx == 16)
            {
                Blocks(c, 1);
                cidx = 0;
            }
        }
    }

    public void Final(Span<byte> mac)
    {
        // The last block, if any, has its 1 after its bytes rather than past the 16th.
        if (cidx != 0)
        {
            Array.Clear(c, cidx, 16 - cidx);
            c[cidx] = 1;
            Blocks(c, 0);
        }

        // Whether h is at least 2^130 - 5, to subtract it once.
        ulong u = 5;
        for (int i = 0; i < 4; i++)
        {
            u += h[i];

            // Stryker disable once Assignment : u is unsigned, which >>= and >>>= shift alike
            u >>= 32;
        }

        u += h[4];

        // Stryker disable once Bitwise : u is unsigned, which >> and >>> shift alike
        u = (u >> 2) * 5;
        for (int i = 0; i < 4; i++)
        {
            u += (ulong)h[i] + pad[i];
            BinaryPrimitives.WriteUInt32LittleEndian(mac[(4 * i)..], (uint)u);

            // Stryker disable once Assignment : u is unsigned, which >>= and >>>= shift alike
            u >>= 32;
        }

        // Stryker disable all : the state is wiped so no copy of it outlives the tag, which no output shows
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(r.AsSpan()));
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pad.AsSpan()));
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(h.AsSpan()));
        CryptographicOperations.ZeroMemory(c);

        // Stryker restore all
    }

    // h = (h + c) * r, with partial reduction modulo 2^130 - 5; end is the 2^128 bit of a whole
    // block, and 0 for the padded last one.
    private void Blocks(ReadOnlySpan<byte> block, uint end)
    {
        uint r0 = r[0], r1 = r[1], r2 = r[2], r3 = r[3];

        // Stryker disable once Bitwise : r is unsigned, which >> and >>> shift alike
        uint rr0 = (r0 >> 2) * 5;

        // Stryker disable once Bitwise : r is unsigned, which >> and >>> shift alike
        uint rr1 = (r1 >> 2) * 5;

        // Stryker disable once Bitwise : r is unsigned, which >> and >>> shift alike
        uint rr2 = (r2 >> 2) * 5;

        // Stryker disable once Bitwise : r is unsigned, which >> and >>> shift alike
        uint rr3 = (r3 >> 2) * 5;
        uint rr4 = r0 & 3;

        ulong s0 = (ulong)h[0] + BinaryPrimitives.ReadUInt32LittleEndian(block);
        ulong s1 = (ulong)h[1] + BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
        ulong s2 = (ulong)h[2] + BinaryPrimitives.ReadUInt32LittleEndian(block[8..]);
        ulong s3 = (ulong)h[3] + BinaryPrimitives.ReadUInt32LittleEndian(block[12..]);
        uint s4 = h[4] + end;

        ulong x0 = (s0 * r0) + (s1 * rr3) + (s2 * rr2) + (s3 * rr1) + (s4 * rr0);
        ulong x1 = (s0 * r1) + (s1 * r0) + (s2 * rr3) + (s3 * rr2) + (s4 * rr1);
        ulong x2 = (s0 * r2) + (s1 * r1) + (s2 * r0) + (s3 * rr3) + (s4 * rr2);
        ulong x3 = (s0 * r3) + (s1 * r2) + (s2 * r1) + (s3 * r0) + (s4 * rr3);
        uint x4 = s4 * rr4;

        // Stryker disable once Bitwise : x is unsigned, which >> and >>> shift alike
        uint u5 = x4 + (uint)(x3 >> 32);

        // Stryker disable once Bitwise : every term is unsigned, which >> and >>> shift alike
        ulong u0 = ((u5 >> 2) * 5UL) + (x0 & 0xffffffff);

        // Stryker disable once Bitwise : every term is unsigned, which >> and >>> shift alike
        ulong u1 = (u0 >> 32) + (x1 & 0xffffffff) + (x0 >> 32);

        // Stryker disable once Bitwise : every term is unsigned, which >> and >>> shift alike
        ulong u2 = (u1 >> 32) + (x2 & 0xffffffff) + (x1 >> 32);

        // Stryker disable once Bitwise : every term is unsigned, which >> and >>> shift alike
        ulong u3 = (u2 >> 32) + (x3 & 0xffffffff) + (x2 >> 32);

        // Stryker disable once Bitwise : u3 is unsigned, which >> and >>> shift alike
        uint u4 = (uint)(u3 >> 32) + (u5 & 3);

        h[0] = (uint)u0;
        h[1] = (uint)u1;
        h[2] = (uint)u2;
        h[3] = (uint)u3;
        h[4] = u4;
    }
}
