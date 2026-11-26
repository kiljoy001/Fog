using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Commands;

// Monocypher's arithmetic modulo 2^255 - 19: fe_frombytes, fe_tobytes, fe_mul, fe_sq, invsqrt
// and fe_invert with their carry, limb for limb. A result may be one of its operands, as in C:
// every function reads what it needs before it writes.
internal static class Fe25519
{
    public static readonly Fe One = Of(1);
    public static readonly Fe Sqrtm1 = Of(-32595792, -7943725, 9377950, 3500415, 12389472, -272473, -25146209, -2005654, 326686, 11406482);
    public static readonly Fe D = Of(-10913610, 13857413, -15372611, 6949391, 114729, -8787816, -6275908, -3247719, -18696448, -12055116);
    public static readonly Fe D2 = Of(-21827239, -5839606, -30745221, 13898782, 229458, 15978800, -12551817, -6495438, 29715968, 9444199);

    public static Fe Of(params ReadOnlySpan<int> limbs)
    {
        Fe h = default;
        limbs.CopyTo(h);
        return h;
    }

    public static void Zero(ref Fe h) => ((Span<int>)h).Clear();

    public static void SetOne(ref Fe h)
    {
        Zero(ref h);
        h[0] = 1;
    }

    public static void Copy(ref Fe h, in Fe f) => ((ReadOnlySpan<int>)f).CopyTo(h);

    public static void Neg(ref Fe h, in Fe f)
    {
        for (int i = 0; i < 10; i++)
        {
            h[i] = -f[i];
        }
    }

    public static void Add(ref Fe h, in Fe f, in Fe g)
    {
        for (int i = 0; i < 10; i++)
        {
            h[i] = f[i] + g[i];
        }
    }

    public static void Sub(ref Fe h, in Fe f, in Fe g)
    {
        for (int i = 0; i < 10; i++)
        {
            h[i] = f[i] - g[i];
        }
    }

    // Swaps f and g when b is 1 and leaves them when it is 0, without a branch on b.
    public static void Cswap(ref Fe f, ref Fe g, int b)
    {
        int mask = -b;
        for (int i = 0; i < 10; i++)
        {
            int x = (f[i] ^ g[i]) & mask;
            f[i] ^= x;
            g[i] ^= x;
        }
    }

    // Copies g into f when b is 1, without a branch on b.
    public static void Ccopy(ref Fe f, in Fe g, int b)
    {
        int mask = -b;
        for (int i = 0; i < 10; i++)
        {
            f[i] ^= (f[i] ^ g[i]) & mask;
        }
    }

    public static void FromBytes(ref Fe h, ReadOnlySpan<byte> s)
    {
        long t0 = BinaryPrimitives.ReadUInt32LittleEndian(s);
        long t1 = Load24(s[4..]) << 6;
        long t2 = Load24(s[7..]) << 5;
        long t3 = Load24(s[10..]) << 3;
        long t4 = Load24(s[13..]) << 2;
        long t5 = BinaryPrimitives.ReadUInt32LittleEndian(s[16..]);
        long t6 = Load24(s[20..]) << 7;
        long t7 = Load24(s[23..]) << 5;
        long t8 = Load24(s[26..]) << 4;

        // The top bit is ignored: EdDSA keeps the sign of x there.
        long t9 = (Load24(s[29..]) & 0x7fffff) << 2;
        Carry(ref h, t0, t1, t2, t3, t4, t5, t6, t7, t8, t9);
    }

    // The number fully reduced, in 32 bytes. The loose limbs are below 2^255 - 19 in size; a
    // negative number has 2^255 - 19 added, by taking 19 off and dropping the bit above.
    public static void ToBytes(Span<byte> s, in Fe h)
    {
        Fe t = h;

        // Stryker disable once Bitwise : rounded or not, the estimate is within one of 19 times the top limb over 2^25, which matters only at a multiple of p, and below p in size there is none
        int half = 1 << 24;
        int q = ((19 * t[9]) + half) >> 25;
        for (int i = 0; i < 5; i++)
        {
            q += t[2 * i];
            q >>= 26;
            q += t[(2 * i) + 1];
            q >>= 25;
        }

        // q is 0 if h is at least zero and -1 if it is below; q times 19 brings it into range.
        q *= 19;
        for (int i = 0; i < 5; i++)
        {
            t[i * 2] += q;
            q = t[i * 2] >> 26;
            t[i * 2] -= q * (1 << 26);
            t[(i * 2) + 1] += q;
            q = t[(i * 2) + 1] >> 25;
            t[(i * 2) + 1] -= q * (1 << 25);
        }

        // Stryker disable once Bitwise : the limbs are unsigned here, which >> and >>> shift alike
        uint r1 = (uint)t[1] >> 6, r2 = (uint)t[2] >> 13, r3 = (uint)t[3] >> 19, r6 = (uint)t[6] >> 7, r7 = (uint)t[7] >> 13, r8 = (uint)t[8] >> 20;
        BinaryPrimitives.WriteUInt32LittleEndian(s, (uint)t[0] | ((uint)t[1] << 26));
        BinaryPrimitives.WriteUInt32LittleEndian(s[4..], r1 | ((uint)t[2] << 19));
        BinaryPrimitives.WriteUInt32LittleEndian(s[8..], r2 | ((uint)t[3] << 13));
        BinaryPrimitives.WriteUInt32LittleEndian(s[12..], r3 | ((uint)t[4] << 6));
        BinaryPrimitives.WriteUInt32LittleEndian(s[16..], (uint)t[5] | ((uint)t[6] << 25));
        BinaryPrimitives.WriteUInt32LittleEndian(s[20..], r6 | ((uint)t[7] << 19));
        BinaryPrimitives.WriteUInt32LittleEndian(s[24..], r7 | ((uint)t[8] << 12));
        BinaryPrimitives.WriteUInt32LittleEndian(s[28..], r8 | ((uint)t[9] << 6));

        // Stryker disable all : the copy is wiped so no number derived from a key outlives the call, which no output shows
        Wipe(ref t);

        // Stryker restore all
    }

    public static void MulSmall(ref Fe h, in Fe f, int g)
    {
        Carry(ref h, f[0] * (long)g, f[1] * (long)g, f[2] * (long)g, f[3] * (long)g, f[4] * (long)g, f[5] * (long)g, f[6] * (long)g, f[7] * (long)g, f[8] * (long)g, f[9] * (long)g);
    }

    public static void Mul(ref Fe h, in Fe f, in Fe g)
    {
        int f0 = f[0], f1 = f[1], f2 = f[2], f3 = f[3], f4 = f[4], f5 = f[5], f6 = f[6], f7 = f[7], f8 = f[8], f9 = f[9];
        int g0 = g[0], g1 = g[1], g2 = g[2], g3 = g[3], g4 = g[4], g5 = g[5], g6 = g[6], g7 = g[7], g8 = g[8], g9 = g[9];
        int ff1 = f1 * 2, ff3 = f3 * 2, ff5 = f5 * 2, ff7 = f7 * 2, ff9 = f9 * 2;
        int gg1 = g1 * 19, gg2 = g2 * 19, gg3 = g3 * 19, gg4 = g4 * 19, gg5 = g5 * 19, gg6 = g6 * 19, gg7 = g7 * 19, gg8 = g8 * 19, gg9 = g9 * 19;

        long t0 = (f0 * (long)g0) + (ff1 * (long)gg9) + (f2 * (long)gg8) + (ff3 * (long)gg7) + (f4 * (long)gg6) + (ff5 * (long)gg5) + (f6 * (long)gg4) + (ff7 * (long)gg3) + (f8 * (long)gg2) + (ff9 * (long)gg1);
        long t1 = (f0 * (long)g1) + (f1 * (long)g0) + (f2 * (long)gg9) + (f3 * (long)gg8) + (f4 * (long)gg7) + (f5 * (long)gg6) + (f6 * (long)gg5) + (f7 * (long)gg4) + (f8 * (long)gg3) + (f9 * (long)gg2);
        long t2 = (f0 * (long)g2) + (ff1 * (long)g1) + (f2 * (long)g0) + (ff3 * (long)gg9) + (f4 * (long)gg8) + (ff5 * (long)gg7) + (f6 * (long)gg6) + (ff7 * (long)gg5) + (f8 * (long)gg4) + (ff9 * (long)gg3);
        long t3 = (f0 * (long)g3) + (f1 * (long)g2) + (f2 * (long)g1) + (f3 * (long)g0) + (f4 * (long)gg9) + (f5 * (long)gg8) + (f6 * (long)gg7) + (f7 * (long)gg6) + (f8 * (long)gg5) + (f9 * (long)gg4);
        long t4 = (f0 * (long)g4) + (ff1 * (long)g3) + (f2 * (long)g2) + (ff3 * (long)g1) + (f4 * (long)g0) + (ff5 * (long)gg9) + (f6 * (long)gg8) + (ff7 * (long)gg7) + (f8 * (long)gg6) + (ff9 * (long)gg5);
        long t5 = (f0 * (long)g5) + (f1 * (long)g4) + (f2 * (long)g3) + (f3 * (long)g2) + (f4 * (long)g1) + (f5 * (long)g0) + (f6 * (long)gg9) + (f7 * (long)gg8) + (f8 * (long)gg7) + (f9 * (long)gg6);
        long t6 = (f0 * (long)g6) + (ff1 * (long)g5) + (f2 * (long)g4) + (ff3 * (long)g3) + (f4 * (long)g2) + (ff5 * (long)g1) + (f6 * (long)g0) + (ff7 * (long)gg9) + (f8 * (long)gg8) + (ff9 * (long)gg7);
        long t7 = (f0 * (long)g7) + (f1 * (long)g6) + (f2 * (long)g5) + (f3 * (long)g4) + (f4 * (long)g3) + (f5 * (long)g2) + (f6 * (long)g1) + (f7 * (long)g0) + (f8 * (long)gg9) + (f9 * (long)gg8);
        long t8 = (f0 * (long)g8) + (ff1 * (long)g7) + (f2 * (long)g6) + (ff3 * (long)g5) + (f4 * (long)g4) + (ff5 * (long)g3) + (f6 * (long)g2) + (ff7 * (long)g1) + (f8 * (long)g0) + (ff9 * (long)gg9);
        long t9 = (f0 * (long)g9) + (f1 * (long)g8) + (f2 * (long)g7) + (f3 * (long)g6) + (f4 * (long)g5) + (f5 * (long)g4) + (f6 * (long)g3) + (f7 * (long)g2) + (f8 * (long)g1) + (f9 * (long)g0);
        Carry(ref h, t0, t1, t2, t3, t4, t5, t6, t7, t8, t9);
    }

    public static void Sq(ref Fe h, in Fe f)
    {
        int f0 = f[0], f1 = f[1], f2 = f[2], f3 = f[3], f4 = f[4], f5 = f[5], f6 = f[6], f7 = f[7], f8 = f[8], f9 = f[9];
        int f0x2 = f0 * 2, f1x2 = f1 * 2, f2x2 = f2 * 2, f3x2 = f3 * 2, f4x2 = f4 * 2, f5x2 = f5 * 2, f6x2 = f6 * 2, f7x2 = f7 * 2;
        int f5x38 = f5 * 38, f6x19 = f6 * 19, f7x38 = f7 * 38, f8x19 = f8 * 19, f9x38 = f9 * 38;

        long t0 = (f0 * (long)f0) + (f1x2 * (long)f9x38) + (f2x2 * (long)f8x19) + (f3x2 * (long)f7x38) + (f4x2 * (long)f6x19) + (f5 * (long)f5x38);
        long t1 = (f0x2 * (long)f1) + (f2 * (long)f9x38) + (f3x2 * (long)f8x19) + (f4 * (long)f7x38) + (f5x2 * (long)f6x19);
        long t2 = (f0x2 * (long)f2) + (f1x2 * (long)f1) + (f3x2 * (long)f9x38) + (f4x2 * (long)f8x19) + (f5x2 * (long)f7x38) + (f6 * (long)f6x19);
        long t3 = (f0x2 * (long)f3) + (f1x2 * (long)f2) + (f4 * (long)f9x38) + (f5x2 * (long)f8x19) + (f6 * (long)f7x38);
        long t4 = (f0x2 * (long)f4) + (f1x2 * (long)f3x2) + (f2 * (long)f2) + (f5x2 * (long)f9x38) + (f6x2 * (long)f8x19) + (f7 * (long)f7x38);
        long t5 = (f0x2 * (long)f5) + (f1x2 * (long)f4) + (f2x2 * (long)f3) + (f6 * (long)f9x38) + (f7x2 * (long)f8x19);
        long t6 = (f0x2 * (long)f6) + (f1x2 * (long)f5x2) + (f2x2 * (long)f4) + (f3x2 * (long)f3) + (f7x2 * (long)f9x38) + (f8 * (long)f8x19);
        long t7 = (f0x2 * (long)f7) + (f1x2 * (long)f6) + (f2x2 * (long)f5) + (f3x2 * (long)f4) + (f8 * (long)f9x38);
        long t8 = (f0x2 * (long)f8) + (f1x2 * (long)f7x2) + (f2x2 * (long)f6) + (f3x2 * (long)f5x2) + (f4 * (long)f4) + (f9 * (long)f9x38);
        long t9 = (f0x2 * (long)f9) + (f1x2 * (long)f8) + (f2x2 * (long)f7) + (f3x2 * (long)f6) + (f4 * (long)f5x2);
        Carry(ref h, t0, t1, t2, t3, t4, t5, t6, t7, t8, t9);
    }

    public static int IsOdd(in Fe f)
    {
        Span<byte> s = stackalloc byte[32];
        ToBytes(s, f);
        return s[0] & 1;
    }

    public static int IsEqual(in Fe f, in Fe g)
    {
        Span<byte> fs = stackalloc byte[32];
        Span<byte> gs = stackalloc byte[32];
        ToBytes(fs, f);
        ToBytes(gs, g);
        return CryptographicOperations.FixedTimeEquals(fs, gs) ? 1 : 0;
    }

    // isr is sqrt(1/x) if x is a square other than zero, sqrt(sqrt(-1)/x) if x is not a
    // square, and zero if x is; the answer is 1 if x is a square or zero. The sign of the root is
    // not chosen. t0 is x^((p-5)/8), and x^((p-1)/4), its square times x, is 1, -1, sqrt(-1) or
    // -sqrt(-1), which says which of t0 and t0 * sqrt(-1) the root is.
    public static int Invsqrt(ref Fe isr, in Fe x)
    {
        Fe t0 = default, t1 = default, t2 = default;
        Sq(ref t0, x);
        Sq(ref t1, t0);
        Sq(ref t1, t1);
        Mul(ref t1, x, t1);
        Mul(ref t0, t0, t1);
        Sq(ref t0, t0);
        Mul(ref t0, t1, t0);
        Sq(ref t1, t0);
        SqTimes(ref t1, 4);
        Mul(ref t0, t1, t0);
        Sq(ref t1, t0);
        SqTimes(ref t1, 9);
        Mul(ref t1, t1, t0);
        Sq(ref t2, t1);
        SqTimes(ref t2, 19);
        Mul(ref t1, t2, t1);
        Sq(ref t1, t1);
        SqTimes(ref t1, 9);
        Mul(ref t0, t1, t0);
        Sq(ref t1, t0);
        SqTimes(ref t1, 49);
        Mul(ref t1, t1, t0);
        Sq(ref t2, t1);
        SqTimes(ref t2, 99);
        Mul(ref t1, t2, t1);
        Sq(ref t1, t1);
        SqTimes(ref t1, 49);
        Mul(ref t0, t1, t0);
        Sq(ref t0, t0);
        Sq(ref t0, t0);
        Mul(ref t0, t0, x);

        // t1 is the quartic character, t2 what it is checked against.
        Sq(ref t1, t0);
        Mul(ref t1, t1, x);

        // Stryker disable once Statement : t2 is otherwise x to a power e with gcd(e - 1, p - 1) = 1, which equals x only at 0 and 1, where the answer is 1 either way
        Zero(ref t2);
        int z0 = IsEqual(x, t2);
        SetOne(ref t2);
        int p1 = IsEqual(t1, t2);
        Neg(ref t2, t2);
        int m1 = IsEqual(t1, t2);
        Neg(ref t2, Sqrtm1);
        int ms = IsEqual(t1, t2);

        Mul(ref isr, t0, Sqrtm1);
        Ccopy(ref isr, t0, 1 - (m1 | ms));

        // Stryker disable all : the working values are wiped so none derived from a key outlives the call, which no output shows
        Wipe(ref t0);
        Wipe(ref t1);
        Wipe(ref t2);

        // Stryker restore all
        return p1 | m1 | z0;
    }

    // 1/x is x times either root of 1/x^2, squared, which takes the root's sign away.
    public static void Invert(ref Fe h, in Fe x)
    {
        Fe tmp = default;
        Sq(ref tmp, x);
        Invsqrt(ref tmp, tmp);
        Sq(ref tmp, tmp);
        Mul(ref h, tmp, x);

        // Stryker disable all : as Invsqrt's
        Wipe(ref tmp);

        // Stryker restore all
    }

    public static void Wipe(ref Fe h) => CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes((Span<int>)h));

    private static void SqTimes(ref Fe h, int n)
    {
        for (int i = 0; i < n; i++)
        {
            Sq(ref h, h);
        }
    }

    private static long Load24(ReadOnlySpan<byte> s) => s[0] | (s[1] << 8) | (s[2] << 16);

    // A carry rounded to nearest: t over 2^bits, half of 2^bits added first.
    private static long Round(long t, int bits) => (t + (1L << (bits - 1))) >> bits;

    // Monocypher's FE_CARRY: each limb brought within 2^25 or 2^24 of zero by a signed carry
    // into the next, rounding to nearest, and the carry out of the top limb brought round to the
    // bottom times 19, as 2^255 is 19 modulo p. The order is C's, which keeps every limb inside
    // 64 bits.
    private static void Carry(ref Fe h, long t0, long t1, long t2, long t3, long t4, long t5, long t6, long t7, long t8, long t9)
    {
        long c;
        c = Round(t0, 26);
        t0 -= c * (1L << 26);
        t1 += c;
        c = Round(t4, 26);
        t4 -= c * (1L << 26);
        t5 += c;
        c = Round(t1, 25);
        t1 -= c * (1L << 25);
        t2 += c;
        c = Round(t5, 25);
        t5 -= c * (1L << 25);
        t6 += c;
        c = Round(t2, 26);
        t2 -= c * (1L << 26);
        t3 += c;
        c = Round(t6, 26);
        t6 -= c * (1L << 26);
        t7 += c;
        c = Round(t3, 25);
        t3 -= c * (1L << 25);
        t4 += c;
        c = Round(t7, 25);
        t7 -= c * (1L << 25);
        t8 += c;
        c = Round(t4, 26);
        t4 -= c * (1L << 26);
        t5 += c;
        c = Round(t8, 26);
        t8 -= c * (1L << 26);
        t9 += c;
        c = Round(t9, 25);
        t9 -= c * (1L << 25);
        t0 += c * 19;
        c = Round(t0, 26);
        t0 -= c * (1L << 26);
        t1 += c;
        h[0] = (int)t0;
        h[1] = (int)t1;
        h[2] = (int)t2;
        h[3] = (int)t3;
        h[4] = (int)t4;
        h[5] = (int)t5;
        h[6] = (int)t6;
        h[7] = (int)t7;
        h[8] = (int)t8;
        h[9] = (int)t9;
    }
}
