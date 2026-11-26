using System.Security.Cryptography;

namespace NinePSharp.Fog.Commands;

// Monocypher 4.0.2's crypto_x25519 and crypto_x25519_public_key: RFC 7748's X25519, the secret
// trimmed to a multiple of 8 with its top bit set, and multiplied into the point by
// Montgomery's ladder, one constant-time swap a bit.
public static class X25519
{
    public const int Keysize = 32;

    private static readonly byte[] Basepoint = [9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public static void SharedSecret(Span<byte> shared, ReadOnlySpan<byte> secret, ReadOnlySpan<byte> theirs)
    {
        Span<byte> e = stackalloc byte[Keysize];
        Trim(e, secret);
        Scalarmult(shared, e, theirs, 255);

        // Stryker disable all : the trimmed secret is wiped so it does not outlive the call, which no output shows
        CryptographicOperations.ZeroMemory(e);

        // Stryker restore all
    }

    public static void PublicKey(Span<byte> pub, ReadOnlySpan<byte> secret) => SharedSecret(pub, secret, Basepoint);

    // crypto_eddsa_trim_scalar, which X25519 and EdDSA both use.
    internal static void Trim(Span<byte> output, ReadOnlySpan<byte> input)
    {
        input[..32].CopyTo(output);
        output[0] &= 248;
        output[31] &= 127;
        output[31] |= 64;
    }

    internal static int Bit(ReadOnlySpan<byte> s, int i)
    {
        if (i < 0)
        {
            return 0;
        }

        // Stryker disable once Bitwise : i is not negative here, which >> and >>> shift alike
        int at = i >> 3;
        int shift = i & 7;

        // Stryker disable once Bitwise : a byte is not negative, which >> and >>> shift alike
        int b = s[at] >> shift;
        return b & 1;
    }

    // The ladder keeps P2 and P3 = P2 + P1 in projective x and z, replacing them each bit by
    // 2 * P2 and P2 + P3 after swapping them as the bit says. A swap is undone only by the next
    // bit's, so the last one follows the loop.
    private static void Scalarmult(Span<byte> q, ReadOnlySpan<byte> scalar, ReadOnlySpan<byte> p, int bits)
    {
        Fe x1 = default, x2 = default, z2 = default, x3 = default, z3 = default, t0 = default, t1 = default;
        Fe25519.FromBytes(ref x1, p);
        Fe25519.SetOne(ref x2);
        Fe25519.Copy(ref x3, x1);
        Fe25519.SetOne(ref z3);
        int swap = 0;
        for (int pos = bits - 1; pos >= 0; --pos)
        {
            int b = Bit(scalar, pos);
            swap ^= b;
            Fe25519.Cswap(ref x2, ref x3, swap);
            Fe25519.Cswap(ref z2, ref z3, swap);
            swap = b;

            Fe25519.Sub(ref t0, x3, z3);
            Fe25519.Sub(ref t1, x2, z2);
            Fe25519.Add(ref x2, x2, z2);
            Fe25519.Add(ref z2, x3, z3);
            Fe25519.Mul(ref z3, t0, x2);
            Fe25519.Mul(ref z2, z2, t1);
            Fe25519.Sq(ref t0, t1);
            Fe25519.Sq(ref t1, x2);
            Fe25519.Add(ref x3, z3, z2);
            Fe25519.Sub(ref z2, z3, z2);
            Fe25519.Mul(ref x2, t1, t0);
            Fe25519.Sub(ref t1, t1, t0);
            Fe25519.Sq(ref z2, z2);
            Fe25519.MulSmall(ref z3, t1, 121666);
            Fe25519.Sq(ref x3, x3);
            Fe25519.Add(ref t0, t0, z3);
            Fe25519.Mul(ref z3, x1, z2);
            Fe25519.Mul(ref z2, t1, t0);
        }

        // Stryker disable once Statement : the scalar is trimmed, so bit 0, whose swap this is, is clear and the swap does nothing
        Fe25519.Cswap(ref x2, ref x3, swap);

        // Stryker disable once Statement : as the swap above
        Fe25519.Cswap(ref z2, ref z3, swap);

        Fe25519.Invert(ref z2, z2);
        Fe25519.Mul(ref x2, x2, z2);
        Fe25519.ToBytes(q, x2);

        // Stryker disable all : the ladder is wiped so nothing derived from the secret outlives the call, which no output shows
        Fe25519.Wipe(ref x1);
        Fe25519.Wipe(ref x2);
        Fe25519.Wipe(ref z2);
        Fe25519.Wipe(ref x3);
        Fe25519.Wipe(ref z3);
        Fe25519.Wipe(ref t0);
        Fe25519.Wipe(ref t1);

        // Stryker restore all
    }
}
