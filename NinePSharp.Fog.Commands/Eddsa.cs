using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Commands;

// Monocypher 4.0.2's EdDSA: crypto_eddsa_key_pair, crypto_eddsa_sign and crypto_eddsa_check,
// RFC 8032's Ed25519 with BLAKE2b-512 for SHA-512. A secret key is the seed and the public key,
// 64 bytes, so the two cannot be mismatched; a signature is R and S, 64 bytes. The check takes
// S only below L and multiplies [S]B - [h]A - R by eight before comparing it with zero, as
// Monocypher does, so a key with a low-order part checks as batch verification would.
public static class Eddsa
{
    public const int Secretsize = 64;
    public const int Publicsize = 32;
    public const int Sigsize = 64;

    private const int PWidth = 3;
    private const int BWidth = 5;
    private const int PSize = 1 << (PWidth - 2);

    private static readonly uint[] L = [0x5cf5d3ed, 0x5812631a, 0xa2f79cd6, 0x14def9de, 0, 0, 0, 0x10000000];

    // 1/2 and (2^256 - 1)/2 modulo L, for the signed comb.
    private static readonly byte[] HalfModL = [247, 233, 122, 46, 141, 49, 9, 44, 107, 206, 123, 81, 239, 124, 111, 10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 8];
    private static readonly byte[] HalfOnes = [142, 74, 204, 70, 186, 24, 118, 107, 184, 231, 190, 57, 250, 173, 119, 99, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 7];

    // The seed is wiped once it is in the secret key.
    public static void KeyPair(Span<byte> secret, Span<byte> pub, Span<byte> seed)
    {
        Span<byte> a = stackalloc byte[64];
        seed[..32].CopyTo(a);
        CryptographicOperations.ZeroMemory(seed[..32]);
        a[..32].CopyTo(secret);
        Blake2b.Hash(64, a[..32]).CopyTo(a);
        X25519.Trim(a, a);
        Scalarbase(secret[32..64], a[..32]);
        secret[32..64].CopyTo(pub);

        // Stryker disable all : the scalar is wiped so it does not outlive the call, which no output shows
        CryptographicOperations.ZeroMemory(a);

        // Stryker restore all
    }

    // r is the hash of the secret prefix and the message, so it is new for every message and
    // known to no one; R = [r]B, h = H(R || A || M) and S = h*a + r, all modulo L.
    public static void Sign(Span<byte> signature, ReadOnlySpan<byte> secret, ReadOnlySpan<byte> message)
    {
        Span<byte> a = stackalloc byte[64];
        Span<byte> r = stackalloc byte[32];
        Span<byte> h = stackalloc byte[32];
        Span<byte> bigr = stackalloc byte[32];
        Blake2b.Hash(64, secret[..32]).CopyTo(a);
        X25519.Trim(a, a);
        HashReduce(r, a[32..], message, default);
        Scalarbase(bigr, r);
        HashReduce(h, bigr, secret[32..64], message);
        bigr.CopyTo(signature);
        MulAdd(signature[32..64], h, a[..32], r);

        // Stryker disable all : the scalar and the nonce are wiped so neither outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(a);
        CryptographicOperations.ZeroMemory(r);

        // Stryker restore all
    }

    public static bool Check(ReadOnlySpan<byte> signature, ReadOnlySpan<byte> pub, ReadOnlySpan<byte> message)
    {
        Span<byte> h = stackalloc byte[32];
        HashReduce(h, signature[..32], pub[..32], message);
        return CheckEquation(signature, pub, h);
    }

    // A 512-bit x modulo L by Barrett's reduction: the quotient estimated as x times
    // floor(2^512 / L) over 2^512, x less that times L, and L taken off once more if it is still
    // L or above. Only the low 256 bits are worked, as the answer is under 2L.
    internal static void ModL(Span<byte> reduced, ReadOnlySpan<uint> x)
    {
        ReadOnlySpan<uint> r = [0x0a2c131b, 0xed9ce5a3, 0x086329a7, 0x2106215d, 0xffffffeb, 0xffffffff, 0xffffffff, 0xffffffff, 0xf];
        Span<uint> xr = stackalloc uint[25];

        // Stryker disable once Statement : stackalloc gives memory already zeroed, as nothing here skips its initialization
        xr.Clear();
        for (int i = 0; i < 9; i++)
        {
            ulong carry = 0;
            for (int j = 0; j < 16; j++)
            {
                carry += xr[i + j] + ((ulong)r[i] * x[j]);
                xr[i + j] = (uint)carry;

                // Stryker disable once Assignment : carry is unsigned, which >>= and >>>= shift alike
                carry >>= 32;
            }

            xr[i + 16] = (uint)carry;
        }

        xr[..8].Clear();

        // Stryker disable once Equality : at i = 8 no word of L is taken, so one more round does nothing
        for (int i = 0; i < 8; i++)
        {
            AddQuotientTimesL(xr, i);
        }

        {
            ulong carry = 1;

            // Stryker disable once Equality : a ninth word would be written past the eight RemoveL reads and those written out
            for (int i = 0; i < 8; i++)
            {
                carry += (ulong)x[i] + (~xr[i] & 0xffffffff);
                xr[i] = (uint)carry;

                // Stryker disable once Assignment : carry is unsigned, which >>= and >>>= shift alike
                carry >>= 32;
            }
        }

        RemoveL(xr, xr[..8]);
        for (int i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(reduced[(4 * i)..], xr[i]);
        }

        // Stryker disable all : the working number is wiped as Monocypher wipes it, which no output shows
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(xr));

        // Stryker restore all
    }

    // [S]B - [h]A, by doubling once a bit from the top and adding the signed digits of h's
    // 3-bit window over -A and S's 5-bit window over B as they fall due; then R is taken off and
    // the difference doubled three times, which must give zero.
    private static bool CheckEquation(ReadOnlySpan<byte> signature, ReadOnlySpan<byte> pub, ReadOnlySpan<byte> h)
    {
        Ge minusA = default, minusR = default;
        ReadOnlySpan<byte> s = signature.Slice(32, 32);
        Span<uint> s32 = stackalloc uint[8];
        Load32(s32, s);
        if (FromBytesNeg(ref minusA, pub) != 0 || FromBytesNeg(ref minusR, signature) != 0 || IsAboveL(s32) != 0)
        {
            return false;
        }

        Span<GeCached> luta = stackalloc GeCached[PSize];
        {
            Ge minusA2 = default, tmp = default;
            Double(ref minusA2, minusA, ref tmp);
            Cache(ref luta[0], minusA);
            for (int i = 1; i < PSize; i++)
            {
                Add(ref tmp, minusA2, luta[i - 1]);
                Cache(ref luta[i], tmp);
            }
        }

        var hslide = new Slide(h);
        var sslide = new Slide(s);
        int at = Math.Max(hslide.NextCheck, sslide.NextCheck);
        ref Ge sum = ref minusA;
        Zero(ref sum);
        Fe t1 = default, t2 = default;
        while (at >= 0)
        {
            Ge tmp = default;
            Double(ref sum, sum, ref tmp);
            int hdigit = hslide.Step(PWidth, at, h);
            int sdigit = sslide.Step(BWidth, at, s);
            if (hdigit > 0)
            {
                Add(ref sum, sum, luta[hdigit / 2]);
            }

            if (hdigit < 0)
            {
                Subtract(ref sum, sum, luta[-hdigit / 2]);
            }

            if (sdigit > 0)
            {
                Madd(ref sum, sum, EddsaTables.BWindow[sdigit / 2], ref t1, ref t2);
            }

            if (sdigit < 0)
            {
                Msub(ref sum, sum, EddsaTables.BWindow[-sdigit / 2], ref t1, ref t2);
            }

            at--;
        }

        GeCached cached = default;
        Cache(ref cached, minusR);
        Add(ref sum, sum, cached);
        Double(ref sum, sum, ref minusR);
        Double(ref sum, sum, ref minusR);
        Double(ref sum, sum, ref minusR);
        Span<byte> check = stackalloc byte[32];
        ToBytes(check, sum);
        Span<byte> zero = stackalloc byte[32];
        zero[0] = 1;
        return CryptographicOperations.FixedTimeEquals(check, zero);
    }

    // [scalar]B by Mike Hamburg's twin signed combs: the scalar is made (scalar + (2^256 - 1)/2)/2
    // modulo L, so that its bits, read as 1 for one and -1 for zero, give the scalar; then each of
    // 32 rounds doubles and adds the comb entry its four teeth in each half choose, looked up
    // without a branch on the scalar.
    private static void Scalarbase(Span<byte> point, ReadOnlySpan<byte> scalar)
    {
        Span<byte> sscalar = stackalloc byte[32];
        MulAdd(sscalar, scalar, HalfModL, HalfOnes);

        Ge p = default, tmpd = default;
        Fe tmpa = default, tmpb = default;
        GePrecomp tmpc = default;

        // Stryker disable once Statement : LookupAdd copies one of the comb's eight entries over all of tmpc before it reads it
        Fe25519.SetOne(ref tmpc.Yp);

        // Stryker disable once Statement : as Yp's
        Fe25519.SetOne(ref tmpc.Ym);
        Zero(ref p);
        LookupAdd(ref p, ref tmpc, ref tmpa, ref tmpb, EddsaTables.CombLow, sscalar, 31);
        LookupAdd(ref p, ref tmpc, ref tmpa, ref tmpb, EddsaTables.CombHigh, sscalar, 31 + 128);
        for (int i = 30; i >= 0; i--)
        {
            Double(ref p, p, ref tmpd);
            LookupAdd(ref p, ref tmpc, ref tmpa, ref tmpb, EddsaTables.CombLow, sscalar, i);
            LookupAdd(ref p, ref tmpc, ref tmpa, ref tmpb, EddsaTables.CombHigh, sscalar, i + 128);
        }

        ToBytes(point, p);

        // Stryker disable all : the working point and scalar are wiped so nothing derived from the secret outlives the call, which no output shows
        Fe25519.Wipe(ref tmpa);
        Fe25519.Wipe(ref tmpb);
        WipeGe(ref tmpd);
        WipeGe(ref p);
        Fe25519.Wipe(ref tmpc.Yp);
        Fe25519.Wipe(ref tmpc.Ym);
        Fe25519.Wipe(ref tmpc.T2);
        CryptographicOperations.ZeroMemory(sscalar);

        // Stryker restore all
    }

    private static void LookupAdd(ref Ge p, ref GePrecomp tmpc, ref Fe tmpa, ref Fe tmpb, GePrecomp[] comb, ReadOnlySpan<byte> scalar, int i)
    {
        byte teeth = (byte)(X25519.Bit(scalar, i) + (X25519.Bit(scalar, i + 32) << 1) + (X25519.Bit(scalar, i + 64) << 2) + (X25519.Bit(scalar, i + 96) << 3));

        // Stryker disable once Bitwise : teeth is a byte, which >> and >>> shift alike
        byte high = (byte)(teeth >> 3);
        byte index = (byte)((teeth ^ (byte)(high - 1)) & 7);
        for (int j = 0; j < 8; j++)
        {
            // Stryker disable once Bitwise : j ^ index less 1 is -1 or 0 to 6, whose bit 8, the one kept, >> and >>> give alike
            int below = ((j ^ index) - 1) >> 8;
            int select = 1 & below;
            Fe25519.Ccopy(ref tmpc.Yp, comb[j].Yp, select);
            Fe25519.Ccopy(ref tmpc.Ym, comb[j].Ym, select);
            Fe25519.Ccopy(ref tmpc.T2, comb[j].T2, select);
        }

        Fe25519.Neg(ref tmpa, tmpc.T2);
        Fe25519.Cswap(ref tmpc.T2, ref tmpa, high ^ 1);
        Fe25519.Cswap(ref tmpc.Yp, ref tmpc.Ym, high ^ 1);
        Madd(ref p, p, tmpc, ref tmpa, ref tmpb);
    }

    private static void Zero(ref Ge p)
    {
        Fe25519.Zero(ref p.X);
        Fe25519.SetOne(ref p.Y);
        Fe25519.SetOne(ref p.Z);

        // Stryker disable once Statement : no use of the zero point reads its T: the check's first step is a doubling, which takes X, Y and Z only, and the comb's point starts with T zero
        Fe25519.Zero(ref p.T);
    }

    private static void ToBytes(Span<byte> s, in Ge h)
    {
        Fe recip = default, x = default, y = default;
        Fe25519.Invert(ref recip, h.Z);
        Fe25519.Mul(ref x, h.X, recip);
        Fe25519.Mul(ref y, h.Y, recip);
        Fe25519.ToBytes(s, y);

        // Stryker disable once Assignment : y is fully reduced, so the top bit of s[31] is clear and | sets it as ^ does
        s[31] ^= (byte)(Fe25519.IsOdd(x) << 7);

        // Stryker disable all : the coordinates are wiped as Monocypher wipes them, which no output shows
        Fe25519.Wipe(ref recip);
        Fe25519.Wipe(ref x);
        Fe25519.Wipe(ref y);

        // Stryker restore all
    }

    // -A from A's encoding: y and the sign of x, x being num times invsqrt(num * den) for
    // num = y^2 - 1 and den = d*y^2 + 1; if num * den is not a square the point is not on the
    // curve. Variable time, for keys and signatures, which are public.
    private static int FromBytesNeg(ref Ge h, ReadOnlySpan<byte> s)
    {
        Fe25519.FromBytes(ref h.Y, s);
        Fe25519.SetOne(ref h.Z);
        Fe25519.Sq(ref h.T, h.Y);
        Fe25519.Mul(ref h.X, h.T, Fe25519.D);
        Fe25519.Sub(ref h.T, h.T, h.Z);
        Fe25519.Add(ref h.X, h.X, h.Z);
        Fe25519.Mul(ref h.X, h.T, h.X);
        if (Fe25519.Invsqrt(ref h.X, h.X) == 0)
        {
            // Stryker disable once Unary : the callers ask only whether the answer is 0
            return -1;
        }

        Fe25519.Mul(ref h.X, h.T, h.X);

        // Stryker disable once Bitwise : s[31] is a byte, which >> and >>> shift alike
        if (Fe25519.IsOdd(h.X) == s[31] >> 7)
        {
            Fe25519.Neg(ref h.X, h.X);
        }

        Fe25519.Mul(ref h.T, h.X, h.Y);
        return 0;
    }

    private static void Cache(ref GeCached c, in Ge p)
    {
        Fe25519.Add(ref c.Yp, p.Y, p.X);
        Fe25519.Sub(ref c.Ym, p.Y, p.X);
        Fe25519.Copy(ref c.Z, p.Z);
        Fe25519.Mul(ref c.T2, p.T, Fe25519.D2);
    }

    // s may be p; each coordinate of p is read before s's is written over it.
    private static void Add(ref Ge s, in Ge p, in GeCached q)
    {
        Fe a = default, b = default;
        Fe25519.Add(ref a, p.Y, p.X);
        Fe25519.Sub(ref b, p.Y, p.X);
        Fe25519.Mul(ref a, a, q.Yp);
        Fe25519.Mul(ref b, b, q.Ym);
        Fe25519.Add(ref s.Y, a, b);
        Fe25519.Sub(ref s.X, a, b);

        Fe25519.Add(ref s.Z, p.Z, p.Z);
        Fe25519.Mul(ref s.Z, s.Z, q.Z);
        Fe25519.Mul(ref s.T, p.T, q.T2);
        Fe25519.Add(ref a, s.Z, s.T);
        Fe25519.Sub(ref b, s.Z, s.T);

        Fe25519.Mul(ref s.T, s.X, s.Y);
        Fe25519.Mul(ref s.X, s.X, b);
        Fe25519.Mul(ref s.Y, s.Y, a);
        Fe25519.Mul(ref s.Z, a, b);
    }

    private static void Subtract(ref Ge s, in Ge p, in GeCached q)
    {
        GeCached neg = default;
        Fe25519.Copy(ref neg.Ym, q.Yp);
        Fe25519.Copy(ref neg.Yp, q.Ym);
        Fe25519.Copy(ref neg.Z, q.Z);
        Fe25519.Neg(ref neg.T2, q.T2);
        Add(ref s, p, neg);
    }

    private static void Madd(ref Ge s, in Ge p, in GePrecomp q, ref Fe a, ref Fe b)
    {
        Fe25519.Add(ref a, p.Y, p.X);
        Fe25519.Sub(ref b, p.Y, p.X);
        Fe25519.Mul(ref a, a, q.Yp);
        Fe25519.Mul(ref b, b, q.Ym);
        Fe25519.Add(ref s.Y, a, b);
        Fe25519.Sub(ref s.X, a, b);

        Fe25519.Add(ref s.Z, p.Z, p.Z);
        Fe25519.Mul(ref s.T, p.T, q.T2);
        Fe25519.Add(ref a, s.Z, s.T);
        Fe25519.Sub(ref b, s.Z, s.T);

        Fe25519.Mul(ref s.T, s.X, s.Y);
        Fe25519.Mul(ref s.X, s.X, b);
        Fe25519.Mul(ref s.Y, s.Y, a);
        Fe25519.Mul(ref s.Z, a, b);
    }

    private static void Msub(ref Ge s, in Ge p, in GePrecomp q, ref Fe a, ref Fe b)
    {
        GePrecomp neg = default;
        Fe25519.Copy(ref neg.Ym, q.Yp);
        Fe25519.Copy(ref neg.Yp, q.Ym);
        Fe25519.Neg(ref neg.T2, q.T2);
        Madd(ref s, p, neg, ref a, ref b);
    }

    // s may be p: q, the scratch point, takes everything from p first.
    private static void Double(ref Ge s, in Ge p, ref Ge q)
    {
        Fe25519.Sq(ref q.X, p.X);
        Fe25519.Sq(ref q.Y, p.Y);
        Fe25519.Sq(ref q.Z, p.Z);
        Fe25519.MulSmall(ref q.Z, q.Z, 2);
        Fe25519.Add(ref q.T, p.X, p.Y);
        Fe25519.Sq(ref s.T, q.T);
        Fe25519.Add(ref q.T, q.Y, q.X);
        Fe25519.Sub(ref q.Y, q.Y, q.X);
        Fe25519.Sub(ref q.X, s.T, q.T);
        Fe25519.Sub(ref q.Z, q.Z, q.Y);

        Fe25519.Mul(ref s.X, q.X, q.Z);
        Fe25519.Mul(ref s.Y, q.T, q.Y);
        Fe25519.Mul(ref s.Z, q.Y, q.Z);
        Fe25519.Mul(ref s.T, q.X, q.T);
    }

    private static void WipeGe(ref Ge p)
    {
        // Stryker disable all : the point is wiped so nothing derived from a secret outlives its use, which no output shows
        Fe25519.Wipe(ref p.X);
        Fe25519.Wipe(ref p.Y);
        Fe25519.Wipe(ref p.Z);
        Fe25519.Wipe(ref p.T);

        // Stryker restore all
    }

    // H(a || b || c) reduced modulo L.
    private static void HashReduce(Span<byte> h, ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<byte> c)
    {
        var ctx = new Blake2b(64);
        ctx.Update(a);
        ctx.Update(b);
        ctx.Update(c);
        Span<byte> hash = stackalloc byte[64];
        ctx.Final(hash);
        Span<uint> x = stackalloc uint[16];
        Load32(x, hash);
        ModL(h, x);
    }

    // r = a*b + c modulo L.
    private static void MulAdd(Span<byte> r, ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<byte> c)
    {
        Span<uint> aa = stackalloc uint[8];
        Span<uint> bb = stackalloc uint[8];
        Span<uint> p = stackalloc uint[16];
        Load32(aa, a);
        Load32(bb, b);
        Load32(p[..8], c);
        for (int i = 0; i < 8; i++)
        {
            ulong carry = 0;
            for (int j = 0; j < 8; j++)
            {
                carry += p[i + j] + ((ulong)aa[i] * bb[j]);
                p[i + j] = (uint)carry;

                // Stryker disable once Assignment : carry is unsigned, which >>= and >>>= shift alike
                carry >>= 32;
            }

            p[i + 8] = (uint)carry;
        }

        ModL(r, p);

        // Stryker disable all : the scalars are wiped so none outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(p));
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(aa));
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(bb));

        // Stryker restore all
    }

    // 1 if x is L or above, 0 if below: the carry out of x - L in two's complement.
    private static int IsAboveL(ReadOnlySpan<uint> x)
    {
        ulong carry = 1;
        for (int i = 0; i < 8; i++)
        {
            carry += (ulong)x[i] + (~L[i] & 0xffffffff);

            // Stryker disable once Assignment : carry is unsigned, which >>= and >>>= shift alike
            carry >>= 32;
        }

        return (int)carry;
    }

    // x - L if x is L or above, x if below; x must be under 2L.
    private static void RemoveL(Span<uint> r, ReadOnlySpan<uint> x)
    {
        ulong carry = (ulong)IsAboveL(x);
        uint mask = ~(uint)carry + 1;
        for (int i = 0; i < 8; i++)
        {
            carry += (ulong)x[i] + (~L[i] & mask);
            r[i] = (uint)carry;

            // Stryker disable once Assignment : carry is unsigned, which >>= and >>>= shift alike
            carry >>= 32;
        }
    }

    // The low 256 bits of the quotient's word i times L, added in at word i.
    private static void AddQuotientTimesL(Span<uint> xr, int i)
    {
        ulong carry = 0;
        for (int j = 0; j < 8 - i; j++)
        {
            carry += xr[i + j] + ((ulong)xr[i + 16] * L[j]);
            xr[i + j] = (uint)carry;

            // Stryker disable once Assignment : carry is unsigned, which >>= and >>>= shift alike
            carry >>= 32;
        }
    }

    private static void Load32(Span<uint> dst, ReadOnlySpan<byte> src)
    {
        for (int i = 0; i < dst.Length; i++)
        {
            dst[i] = BinaryPrimitives.ReadUInt32LittleEndian(src[(4 * i)..]);
        }
    }

    // Roberto Maria Avanzi's sliding windows, left to right, a signed odd digit at a time: a
    // window opens where two neighbouring bits differ, at most width bits wide, and its digit is
    // due at its lowest set bit. The scalars are below L, under 2^253, so bit 252 is the highest
    // looked at.
    internal struct Slide
    {
        public int NextCheck;
        private int nextIndex;
        private int nextDigit;

        public Slide(ReadOnlySpan<byte> scalar)
        {
            int i = 252;
            while (i > 0 && X25519.Bit(scalar, i) == 0)
            {
                i--;
            }

            NextCheck = i + 1;
            nextIndex = -1;

            // Stryker disable once Unary : the digit is given only at nextIndex, set with it, and no step looks at bit -1
            nextDigit = -1;
        }

        public int Step(int width, int i, ReadOnlySpan<byte> scalar)
        {
            if (i == NextCheck)
            {
                if (X25519.Bit(scalar, i) == X25519.Bit(scalar, i - 1))
                {
                    NextCheck--;
                }
                else
                {
                    int w = Math.Min(width, i + 1);
                    int v = -(X25519.Bit(scalar, i) << (w - 1));
                    for (int j = 0; j < w - 1; j++)
                    {
                        v += X25519.Bit(scalar, i - (w - 1) + j) << j;
                    }

                    v += X25519.Bit(scalar, i - w);
                    int lsb = v & (~v + 1);
                    int s = ((lsb & 0xAA) != 0 ? 1 : 0) | ((lsb & 0xCC) != 0 ? 2 : 0) | ((lsb & 0xF0) != 0 ? 4 : 0);
                    nextIndex = i - (w - 1) + s;
                    nextDigit = v >> s;
                    NextCheck -= w;
                }
            }

            return i == nextIndex ? nextDigit : 0;
        }
    }
}
