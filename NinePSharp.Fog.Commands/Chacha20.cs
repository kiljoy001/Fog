using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Commands;

// Monocypher 4.0.2's ChaCha20: crypto_chacha20_h, HChaCha20, which makes XChaCha20's subkey, and
// crypto_chacha20_djb, the stream with an 8-byte nonce and a 64-bit block counter, exclusive-ored
// into the text in place. The stream alone is the stream exclusive-ored into zeros.
public static class Chacha20
{
    public const int Keysize = 32;
    private const int Blocksize = 64;

    // "expand 32-byte k" as four little-endian words.
    private static readonly uint[] Constant = [0x61707865, 0x3320646e, 0x79622d32, 0x6b206574];

    public static void H(Span<byte> output, ReadOnlySpan<byte> key, ReadOnlySpan<byte> input)
    {
        Span<uint> block = stackalloc uint[16];
        Setup(block, key);
        for (int i = 0; i < 4; i++)
        {
            block[12 + i] = BinaryPrimitives.ReadUInt32LittleEndian(input[(4 * i)..]);
        }

        Rounds(block, block);

        // Only the constant's and the input's words, without the feed-forward, so the rounds
        // cannot be reversed to the key.
        for (int i = 0; i < 4; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(output[(4 * i)..], block[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(output[(16 + (4 * i))..], block[12 + i]);
        }

        // Stryker disable once Statement : the block is wiped so no copy of it outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(block));
    }

    public static void Djb(Span<byte> text, ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ulong counter)
    {
        Span<uint> input = stackalloc uint[16];
        Span<uint> pool = stackalloc uint[16];
        Span<byte> stream = stackalloc byte[Blocksize];
        Setup(input, key);
        input[14] = BinaryPrimitives.ReadUInt32LittleEndian(nonce);
        input[15] = BinaryPrimitives.ReadUInt32LittleEndian(nonce[4..]);

        // Stryker disable once Equality : a block made at the end of the text has no byte of it to change
        for (int at = 0; at < text.Length; at += Blocksize, counter++)
        {
            input[12] = (uint)counter;

            // Stryker disable once Bitwise : counter is unsigned, which >> and >>> shift alike
            input[13] = (uint)(counter >> 32);
            Rounds(pool, input);
            for (int j = 0; j < 16; j++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(stream[(4 * j)..], pool[j] + input[j]);
            }

            Span<byte> t = text[at..Math.Min(at + Blocksize, text.Length)];
            for (int j = 0; j < t.Length; j++)
            {
                t[j] ^= stream[j];
            }
        }

        // Stryker disable all : the state is wiped so no copy of it outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(input));
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pool));
        CryptographicOperations.ZeroMemory(stream);

        // Stryker restore all
    }

    private static void Setup(Span<uint> block, ReadOnlySpan<byte> key)
    {
        Constant.CopyTo(block);
        for (int i = 0; i < 8; i++)
        {
            block[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(4 * i)..]);
        }
    }

    private static void Quarterround(Span<uint> t, int a, int b, int c, int d)
    {
        t[a] += t[b];
        t[d] = BitOperations.RotateLeft(t[d] ^ t[a], 16);
        t[c] += t[d];
        t[b] = BitOperations.RotateLeft(t[b] ^ t[c], 12);
        t[a] += t[b];
        t[d] = BitOperations.RotateLeft(t[d] ^ t[a], 8);
        t[c] += t[d];
        t[b] = BitOperations.RotateLeft(t[b] ^ t[c], 7);
    }

    // Twenty rounds, a column round and a diagonal round each time round.
    private static void Rounds(Span<uint> output, ReadOnlySpan<uint> input)
    {
        Span<uint> t = stackalloc uint[16];
        input.CopyTo(t);
        for (int i = 0; i < 10; i++)
        {
            Quarterround(t, 0, 4, 8, 12);
            Quarterround(t, 1, 5, 9, 13);
            Quarterround(t, 2, 6, 10, 14);
            Quarterround(t, 3, 7, 11, 15);
            Quarterround(t, 0, 5, 10, 15);
            Quarterround(t, 1, 6, 11, 12);
            Quarterround(t, 2, 7, 8, 13);
            Quarterround(t, 3, 4, 9, 14);
        }

        t.CopyTo(output);
    }
}
