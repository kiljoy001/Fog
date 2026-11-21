using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Commands;

// Monocypher 4.0.2's crypto_aead_lock and crypto_aead_unlock: XChaCha20-Poly1305 as
// draft-irtf-cfrg-xchacha defines it. HChaCha20 of the key and the nonce's first 16 bytes is the
// subkey; ChaCha20 under it with the nonce's last 8 bytes gives Poly1305's key at block 0 and the
// stream from block 1; the tag covers the associated data and the ciphertext, each padded to 16
// bytes, and their lengths.
public static class Aead
{
    public const int Noncesize = 24;
    public const int Macsize = Poly1305.Macsize;

    private static readonly byte[] Zero = new byte[16];

    public static void Lock(Span<byte> cipher, Span<byte> mac, ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ad, ReadOnlySpan<byte> plain)
    {
        Span<byte> subkey = stackalloc byte[Chacha20.Keysize];

        // Zeroed, as stackalloc is, so ChaCha20 leaves its stream in it.
        Span<byte> authkey = stackalloc byte[64];
        Chacha20.H(subkey, key, nonce[..16]);
        Chacha20.Djb(authkey, subkey, nonce[16..], 0);
        plain.CopyTo(cipher);
        Chacha20.Djb(cipher[..plain.Length], subkey, nonce[16..], 1);
        Auth(mac, authkey[..Poly1305.Keysize], ad, cipher[..plain.Length]);

        // Stryker disable all : the keys are wiped so no copy of them outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(subkey);
        CryptographicOperations.ZeroMemory(authkey);

        // Stryker restore all
    }

    // The tag is checked in constant time before anything is decrypted; on a mismatch plain is
    // left as it was and the answer is false.
    public static bool Unlock(Span<byte> plain, ReadOnlySpan<byte> mac, ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ad, ReadOnlySpan<byte> cipher)
    {
        Span<byte> subkey = stackalloc byte[Chacha20.Keysize];
        Span<byte> authkey = stackalloc byte[64];
        Span<byte> real = stackalloc byte[Macsize];
        Chacha20.H(subkey, key, nonce[..16]);
        Chacha20.Djb(authkey, subkey, nonce[16..], 0);
        Auth(real, authkey[..Poly1305.Keysize], ad, cipher);
        bool ok = CryptographicOperations.FixedTimeEquals(real, mac[..Macsize]);
        if (ok)
        {
            cipher.CopyTo(plain);
            Chacha20.Djb(plain[..cipher.Length], subkey, nonce[16..], 1);
        }

        // Stryker disable all : the keys are wiped so no copy of them outlives the call, which no output shows
        CryptographicOperations.ZeroMemory(subkey);
        CryptographicOperations.ZeroMemory(authkey);
        CryptographicOperations.ZeroMemory(real);

        // Stryker restore all
        return ok;
    }

    private static void Auth(Span<byte> mac, ReadOnlySpan<byte> authkey, ReadOnlySpan<byte> ad, ReadOnlySpan<byte> cipher)
    {
        Span<byte> sizes = stackalloc byte[16];
        BinaryPrimitives.WriteUInt64LittleEndian(sizes, (ulong)ad.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(sizes[8..], (ulong)cipher.Length);
        var p = new Poly1305(authkey);
        p.Update(ad);
        p.Update(Zero.AsSpan(0, Gap(ad.Length)));
        p.Update(cipher);
        p.Update(Zero.AsSpan(0, Gap(cipher.Length)));
        p.Update(sizes);
        p.Final(mac);
    }

    // The bytes that pad n to a multiple of 16.
    private static int Gap(int n) => -n & 15;
}
