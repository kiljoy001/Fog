using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Commands;

// Monocypher 4.0.2's BLAKE2b, RFC 7693: crypto_blake2b_keyed_init, crypto_blake2b_update and
// crypto_blake2b_final, a hash of 1 to 64 bytes, keyed with up to 64 bytes or not. The input is
// buffered a byte at a time rather than a word at a time; the blocks compressed are the same.
public sealed class Blake2b
{
    public const int Maxhash = 64;
    private const int Block = 128;

    private static readonly ulong[] Iv =
    [
        0x6a09e667f3bcc908, 0xbb67ae8584caa73b, 0x3c6ef372fe94f82b, 0xa54ff53a5f1d36f1,
        0x510e527fade682d1, 0x9b05688c2b3e6c1f, 0x1f83d9abfb41bd6b, 0x5be0cd19137e2179,
    ];

    // The message schedule of RFC 7693; rounds 10 and 11 repeat rounds 0 and 1.
    private static readonly byte[][] Sigma =
    [
        [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15],
        [14, 10, 4, 8, 9, 15, 13, 6, 1, 12, 0, 2, 11, 7, 5, 3],
        [11, 8, 12, 0, 5, 2, 15, 13, 10, 14, 3, 6, 7, 1, 9, 4],
        [7, 9, 3, 1, 13, 12, 11, 14, 2, 6, 5, 10, 4, 0, 15, 8],
        [9, 0, 5, 7, 2, 4, 10, 15, 14, 1, 11, 12, 6, 8, 3, 13],
        [2, 12, 6, 10, 0, 11, 8, 3, 4, 13, 7, 5, 15, 14, 1, 9],
        [12, 5, 1, 15, 14, 13, 4, 10, 0, 7, 6, 3, 9, 2, 8, 11],
        [13, 11, 7, 14, 12, 1, 3, 9, 5, 0, 15, 4, 8, 6, 2, 10],
        [6, 15, 14, 9, 11, 3, 0, 8, 12, 2, 13, 7, 1, 4, 10, 5],
        [10, 2, 8, 4, 7, 6, 1, 5, 15, 11, 9, 14, 3, 12, 13, 0],
    ];

    private readonly ulong[] hash = new ulong[8];
    private readonly byte[] input = new byte[Block];
    private readonly int hashSize;

    // The bytes compressed so far. RFC 7693's counter is 128 bits; its high word stays zero
    // below 2^64 bytes, which no caller comes near.
    private ulong offset;
    private int idx;

    public Blake2b(int hashSize, ReadOnlySpan<byte> key = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hashSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hashSize, Maxhash);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(key.Length, Maxhash);
        Iv.CopyTo(hash, 0);
        hash[0] ^= 0x01010000UL ^ ((ulong)key.Length << 8) ^ (ulong)hashSize;
        this.hashSize = hashSize;

        // A key is the first block, padded with zeros.
        if (key.Length > 0)
        {
            key.CopyTo(input);
            idx = Block;
        }
    }

    public static byte[] Hash(int hashSize, ReadOnlySpan<byte> message, ReadOnlySpan<byte> key = default)
    {
        var b = new Blake2b(hashSize, key);
        b.Update(message);
        byte[] h = new byte[hashSize];
        b.Final(h);
        return h;
    }

    public void Update(ReadOnlySpan<byte> message)
    {
        foreach (byte c in message)
        {
            // A full block is compressed only when more follows, so the last is compressed last.
            if (idx == Block)
            {
                Compress(false);
                Array.Clear(input);
                idx = 0;
            }

            input[idx++] = c;
        }
    }

    public void Final(Span<byte> h)
    {
        Compress(true);
        Span<byte> all = stackalloc byte[Maxhash];
        for (int i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(all[(8 * i)..], hash[i]);
        }

        all[..hashSize].CopyTo(h);

        // Stryker disable all : the state is wiped so no copy of it outlives the hash, which no output shows
        CryptographicOperations.ZeroMemory(all);
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(hash.AsSpan()));
        CryptographicOperations.ZeroMemory(input);

        // Stryker restore all
    }

    private static void G(Span<ulong> v, int a, int b, int c, int d, ulong x, ulong y)
    {
        v[a] += v[b] + x;
        v[d] = BitOperations.RotateRight(v[d] ^ v[a], 32);
        v[c] += v[d];
        v[b] = BitOperations.RotateRight(v[b] ^ v[c], 24);
        v[a] += v[b] + y;
        v[d] = BitOperations.RotateRight(v[d] ^ v[a], 16);
        v[c] += v[d];
        v[b] = BitOperations.RotateRight(v[b] ^ v[c], 63);
    }

    private void Compress(bool last)
    {
        offset += (ulong)idx;
        Span<ulong> m = stackalloc ulong[16];
        for (int i = 0; i < 16; i++)
        {
            m[i] = BinaryPrimitives.ReadUInt64LittleEndian(input.AsSpan(8 * i));
        }

        Span<ulong> v = stackalloc ulong[16];
        hash.CopyTo(v);
        Iv.CopyTo(v[8..]);
        v[12] ^= offset;
        if (last)
        {
            v[14] = ~v[14];
        }

        for (int r = 0; r < 12; r++)
        {
            byte[] s = Sigma[r % 10];
            G(v, 0, 4, 8, 12, m[s[0]], m[s[1]]);
            G(v, 1, 5, 9, 13, m[s[2]], m[s[3]]);
            G(v, 2, 6, 10, 14, m[s[4]], m[s[5]]);
            G(v, 3, 7, 11, 15, m[s[6]], m[s[7]]);
            G(v, 0, 5, 10, 15, m[s[8]], m[s[9]]);
            G(v, 1, 6, 11, 12, m[s[10]], m[s[11]]);
            G(v, 2, 7, 8, 13, m[s[12]], m[s[13]]);
            G(v, 3, 4, 9, 14, m[s[14]], m[s[15]]);
        }

        for (int i = 0; i < 8; i++)
        {
            hash[i] ^= v[i] ^ v[i + 8];
        }
    }
}
