using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Commands;

// Monocypher 4.0.2's crypto_argon2 for Argon2id, RFC 9106, version 0x13: the lanes filled one
// after another, as Monocypher fills them, which gives the same blocks as threads would. The key
// and the associated data are RFC 9106's secret and associated data, Monocypher's extras.
public static class Argon2
{
    private const int Words = 128;
    private const uint Version = 0x13;
    private const uint Id = 2;

    public static void Argon2id(Span<byte> hash, ReadOnlySpan<byte> pass, ReadOnlySpan<byte> salt, uint blocks, uint passes, uint lanes, ReadOnlySpan<byte> key = default, ReadOnlySpan<byte> ad = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hash.Length, 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(passes, 1u);
        ArgumentOutOfRangeException.ThrowIfLessThan(lanes, 1u);
        ArgumentOutOfRangeException.ThrowIfLessThan(blocks, 8u * lanes);

        uint segmentSize = blocks / lanes / 4;
        uint laneSize = segmentSize * 4;
        uint nbBlocks = laneSize * lanes;
        ulong[] work = new ulong[(long)nbBlocks * Words];
        Fill(work, hash.Length, pass, salt, key, ad, blocks, passes, lanes, laneSize);

        Span<ulong> tmp = stackalloc ulong[Words];
        Span<ulong> index = stackalloc ulong[Words];
        bool constantTime = true;
        for (uint pas = 0; pas < passes; pas++)
        {
            for (uint slice = 0; slice < 4; slice++)
            {
                // Blocks 0 and 1 of each lane are filled before the first pass.
                uint passOffset = pas == 0 && slice == 0 ? 2u : 0u;
                uint sliceOffset = slice * segmentSize;

                // Argon2id indexes by the counter for the first half of the first pass, then by
                // the data.
                if (slice == 2)
                {
                    constantTime = false;
                }

                for (uint segment = 0; segment < lanes; segment++)
                {
                    uint indexCtr = 1;
                    for (uint block = passOffset; block < segmentSize; block++)
                    {
                        uint segmentStart = (segment * laneSize) + sliceOffset;
                        uint current = segmentStart + block;
                        uint previous = block == 0 && sliceOffset == 0 ? segmentStart + laneSize - 1 : current - 1;

                        ulong seed;
                        if (constantTime)
                        {
                            if (block == passOffset || block % Words == 0)
                            {
                                index.Clear();
                                index[0] = pas;
                                index[1] = segment;
                                index[2] = slice;
                                index[3] = nbBlocks;
                                index[4] = passes;
                                index[5] = Id;
                                index[6] = indexCtr++;
                                Shuffle(index, tmp);
                                Shuffle(index, tmp);
                            }

                            seed = index[(int)(block % Words)];
                        }
                        else
                        {
                            seed = work[(long)previous * Words];
                        }

                        // The reference set: the last three slices that exist, and the blocks of
                        // this segment made so far, or one fewer if the lane is another's.
                        uint nextSlice = ((slice + 1) % 4) * segmentSize;
                        uint windowStart = pas == 0 ? 0 : nextSlice;
                        uint nbSegments = pas == 0 ? slice : 3;
                        ulong lane = pas == 0 && slice == 0 ? segment : (seed >> 32) % lanes;
                        uint windowSize = (nbSegments * segmentSize) + (lane == segment ? block - 1 : block == 0 ? uint.MaxValue : 0);

                        ulong j1 = seed & 0xffffffff;
                        ulong x = (j1 * j1) >> 32;
                        ulong y = (windowSize * x) >> 32;
                        ulong z = windowSize - 1 - y;
                        ulong reference = (lane * laneSize) + ((windowStart + z) % laneSize);

                        Span<ulong> cur = work.AsSpan((int)(current * Words), Words);
                        Span<ulong> prev = work.AsSpan((int)(previous * Words), Words);
                        Span<ulong> refb = work.AsSpan((int)(reference * Words), Words);
                        for (int i = 0; i < Words; i++)
                        {
                            tmp[i] = prev[i] ^ refb[i];
                        }

                        if (pas == 0)
                        {
                            tmp.CopyTo(cur);
                        }
                        else
                        {
                            Xor(cur, tmp);
                        }

                        Rounds(tmp);
                        Xor(cur, tmp);
                    }
                }
            }
        }

        // The last blocks of the lanes, exclusive-ored together, are hashed into the output.
        Span<ulong> last = work.AsSpan((int)((laneSize - 1) * Words), Words);
        for (uint l = 1; l < lanes; l++)
        {
            Xor(last, work.AsSpan((int)((((l + 1) * laneSize) - 1) * Words), Words));
        }

        byte[] final = new byte[Words * 8];
        for (int i = 0; i < Words; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(final.AsSpan(8 * i), last[i]);
        }

        Extended(hash, final);

        // Stryker disable all : the blocks are wiped so no copy of them outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(work.AsSpan()));
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(tmp));
        CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(index));
        CryptographicOperations.ZeroMemory(final);

        // Stryker restore all
    }

    // H0 from the parameters and inputs, then the first two blocks of each lane from it.
    private static void Fill(ulong[] work, int hashSize, ReadOnlySpan<byte> pass, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> key, ReadOnlySpan<byte> ad, uint blocks, uint passes, uint lanes, uint laneSize)
    {
        var b = new Blake2b(Blake2b.Maxhash);
        Update32(b, lanes);
        Update32(b, (uint)hashSize);
        Update32(b, blocks);
        Update32(b, passes);
        Update32(b, Version);
        Update32(b, Id);
        Update32(b, (uint)pass.Length);
        b.Update(pass);
        Update32(b, (uint)salt.Length);
        b.Update(salt);
        Update32(b, (uint)key.Length);
        b.Update(key);
        Update32(b, (uint)ad.Length);
        b.Update(ad);
        byte[] initial = new byte[Blake2b.Maxhash + 8];
        b.Final(initial);

        byte[] area = new byte[Words * 8];
        for (uint l = 0; l < lanes; l++)
        {
            for (uint i = 0; i < 2; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(initial.AsSpan(Blake2b.Maxhash), i);
                BinaryPrimitives.WriteUInt32LittleEndian(initial.AsSpan(Blake2b.Maxhash + 4), l);
                Extended(area, initial);
                Span<ulong> blk = work.AsSpan((int)(((l * laneSize) + i) * Words), Words);
                for (int w = 0; w < Words; w++)
                {
                    blk[w] = BinaryPrimitives.ReadUInt64LittleEndian(area.AsSpan(8 * w));
                }
            }
        }

        // Stryker disable all : the hashes are wiped so no copy of them outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(initial);
        CryptographicOperations.ZeroMemory(area);

        // Stryker restore all
    }

    private static void Update32(Blake2b b, uint v)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, v);
        b.Update(buf);
    }

    // H', BLAKE2b with an output of any length: 64 bytes at most at once, and past 64 a chain of
    // 64-byte hashes each giving its first 32 bytes, the last giving all it has.
    private static void Extended(Span<byte> digest, ReadOnlySpan<byte> input)
    {
        var b = new Blake2b(Math.Min(digest.Length, Blake2b.Maxhash));
        Update32(b, (uint)digest.Length);
        b.Update(input);
        b.Final(digest);
        if (digest.Length > Blake2b.Maxhash)
        {
            int r = ((digest.Length + 31) >> 5) - 2;
            int at = 0;
            for (int i = 1; i < r; i++, at += 32)
            {
                Blake2b.Hash(Blake2b.Maxhash, digest.Slice(at, Blake2b.Maxhash)).CopyTo(digest[(at + 32)..]);
            }

            Blake2b.Hash(digest.Length - (32 * r), digest.Slice(at, Blake2b.Maxhash)).CopyTo(digest[(at + 32)..]);
        }
    }

    private static void Xor(Span<ulong> o, ReadOnlySpan<ulong> i)
    {
        for (int w = 0; w < Words; w++)
        {
            o[w] ^= i[w];
        }
    }

    // index = G(G(index)), each G fed forward, for the counter-indexed half.
    private static void Shuffle(Span<ulong> index, Span<ulong> tmp)
    {
        index.CopyTo(tmp);
        Rounds(index);
        Xor(index, tmp);
    }

    private static void Mix(Span<ulong> v, int a, int b, int c, int d)
    {
        v[a] += v[b] + (((ulong)(uint)v[a] * (uint)v[b]) << 1);
        v[d] = BitOperations.RotateRight(v[d] ^ v[a], 32);
        v[c] += v[d] + (((ulong)(uint)v[c] * (uint)v[d]) << 1);
        v[b] = BitOperations.RotateRight(v[b] ^ v[c], 24);
        v[a] += v[b] + (((ulong)(uint)v[a] * (uint)v[b]) << 1);
        v[d] = BitOperations.RotateRight(v[d] ^ v[a], 16);
        v[c] += v[d] + (((ulong)(uint)v[c] * (uint)v[d]) << 1);
        v[b] = BitOperations.RotateRight(v[b] ^ v[c], 63);
    }

    private static void Round(Span<ulong> b, int i0, int i1, int i2, int i3, int i4, int i5, int i6, int i7, int i8, int i9, int i10, int i11, int i12, int i13, int i14, int i15)
    {
        Mix(b, i0, i4, i8, i12);
        Mix(b, i1, i5, i9, i13);
        Mix(b, i2, i6, i10, i14);
        Mix(b, i3, i7, i11, i15);
        Mix(b, i0, i5, i10, i15);
        Mix(b, i1, i6, i11, i12);
        Mix(b, i2, i7, i8, i13);
        Mix(b, i3, i4, i9, i14);
    }

    // The permutation P over the block's columns, then over its rows.
    private static void Rounds(Span<ulong> b)
    {
        for (int i = 0; i < Words; i += 16)
        {
            Round(b, i, i + 1, i + 2, i + 3, i + 4, i + 5, i + 6, i + 7, i + 8, i + 9, i + 10, i + 11, i + 12, i + 13, i + 14, i + 15);
        }

        for (int i = 0; i < 16; i += 2)
        {
            Round(b, i, i + 1, i + 16, i + 17, i + 32, i + 33, i + 48, i + 49, i + 64, i + 65, i + 80, i + 81, i + 96, i + 97, i + 112, i + 113);
        }
    }
}
