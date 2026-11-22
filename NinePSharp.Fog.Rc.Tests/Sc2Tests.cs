using System.Buffers.Binary;
using System.Text;
using NinePSharp.Fog.Commands;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// secstore2's file format: sc2test.c's frozen vector, which the C build writes on Alpine and
// 9front alike, its tamper checks, and each header the format refuses.
public sealed class Sc2Tests : IDisposable
{
    private const string Pass = "correct horse battery staple";
    private const string Plain = "key proto=pass service=test user=alice !password=hunter2\nkey proto=pass service=other user=bob !password=correct-horse\n";

    // The plaintexts put into the stores in Data/sc2.
    private const string Factotum = "key proto=pass service=test user=alice !password=hunter2\nkey proto=pass service=other user=alice !password=swordfish\n";

    private static readonly string Notes = string.Concat(Enumerable.Range(1, 6).Select(i => $"line {i} of the notes, long enough to run past one ChaCha20 block\n"));

    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Data", "sc2");

    public void Dispose() => Sc2.Kdf.Value = null;

    [Fact]
    public void ASealedFileIsTheCBuildsFrozenVector()
    {
        (byte[] blob, _) = Frozen();
        Assert.Equal("2269e11358d8f53c36721ad9ff13c452b29d422fafaf3b48f42c9dce52c80cb7", Convert.ToHexString(Sc2.Digest(blob)).ToLowerInvariant());
    }

    [Fact]
    public void TheFrozenVectorOpensToItsPlaintextAndHeader()
    {
        (byte[] blob, _) = Frozen();
        Assert.Null(Sc2.Open(blob, Encoding.ASCII.GetBytes(Pass), out byte[] pt, out Sc2head h));
        Assert.Equal(Plain, Encoding.ASCII.GetString(pt));
        Assert.Equal((7u, 3u, 3u, 65536u, 1u), (h.Epoch, h.Rev, h.T, h.M, h.P));
        Assert.Equal(("alice", "factotum"), (h.Owner, h.Name));
        Assert.Equal(Count(Sc2.Saltlen, 0x10), h.Salt);
        Assert.Equal(Count(Sc2.Noncelen, 0x40), h.Nonce);
        Assert.Equal((uint)Plain.Length, h.Ptxlen);
    }

    [Fact]
    public void AWrongPasswordOpensNothing()
    {
        (byte[] blob, _) = Frozen();
        Assert.Equal("wrong password or corrupt file", Sc2.Open(blob, "wrong"u8, out byte[] pt, out _));
        Assert.Empty(pt);
    }

    [Theory]
    [InlineData(Sc2.Hdrlen + 2)]
    [InlineData(-Sc2.Diglen - 3)]
    [InlineData(-Sc2.Diglen - Sc2.Taglen)]
    public void AChangedByteIsCaughtByTheDigest(int at)
    {
        byte[] blob = Sealed(out _);
        blob[at < 0 ? blob.Length + at : at] ^= 1;
        Assert.Equal("corrupt file (digest mismatch)", OpenWithKey(blob));
    }

    [Fact]
    public void AChangedDigestIsCaught()
    {
        byte[] blob = Sealed(out _);
        blob[^1] ^= 1;
        Assert.Equal("corrupt file (digest mismatch)", OpenWithKey(blob));
    }

    // Someone who can write the file changes a byte and makes the digest again: the tag, which
    // covers the header, owner, name and ciphertext, still refuses it.
    [Theory]
    [InlineData(8)]
    [InlineData(24)]
    [InlineData(40)]
    [InlineData(68)]
    [InlineData(72)]
    [InlineData(84)]
    [InlineData(Sc2.Hdrlen)]
    [InlineData(Sc2.Hdrlen + 5)]
    [InlineData(-Sc2.Diglen - 20)]
    [InlineData(-Sc2.Diglen - 1)]
    public void AChangedByteWithItsDigestMadeAgainIsCaughtByTheTag(int at)
    {
        byte[] blob = Sealed(out _);
        blob[at < 0 ? blob.Length + at : at] ^= 1;
        Sc2.Digest(blob.AsSpan(0, blob.Length - Sc2.Diglen)).CopyTo(blob, blob.Length - Sc2.Diglen);
        Assert.Equal("wrong password or corrupt file", OpenWithKey(blob));
    }

    [Theory]
    [InlineData(0, "not a secstore2 file")]
    [InlineData(3, "not a secstore2 file")]
    [InlineData(4, "unsupported secstore2 version")]
    [InlineData(5, "unsupported secstore2 algorithms")]
    [InlineData(6, "unsupported secstore2 algorithms")]
    [InlineData(7, "unsupported secstore2 algorithms")]
    [InlineData(20, "unsupported key length")]
    public void AHeaderOfAnotherKindIsRefused(int at, string why)
    {
        byte[] blob = Sealed(out _);
        blob[at] ^= 1;
        Assert.Equal(why, Sc2.Parse(blob, out _));
    }

    [Fact]
    public void ABlobTooShortForAHeaderTagAndDigestIsRefused()
    {
        Assert.Equal("file too short", Sc2.Parse(new byte[Sc2.Hdrlen + Sc2.Taglen + Sc2.Diglen - 1], out _));
        byte[] blob = Sealed(out _);
        Assert.Null(Sc2.Parse(blob, out _));

        // No owner, no name and no plaintext is the shortest blob there is.
        Assert.Null(Sc2.SealKey(Sc2.Init(string.Empty, string.Empty), Key(), [], out byte[] shortest));
        Assert.Equal(Sc2.Hdrlen + Sc2.Taglen + Sc2.Diglen, shortest.Length);
        Assert.Null(Sc2.Parse(shortest, out _));
    }

    [Theory]
    [InlineData(76, Sc2.Ownermax + 1, "owner or name too long")]
    [InlineData(80, Sc2.Namemax + 1, "owner or name too long")]
    [InlineData(64, Sc2.Maxpt + 1, "plaintext too large")]
    [InlineData(64, 0, "length mismatch (truncated or padded)")]
    public void ALengthTheBlobCannotHoldIsRefused(int at, int value, string why)
    {
        byte[] blob = Sealed(out _);
        BinaryPrimitives.WriteUInt32LittleEndian(blob.AsSpan(at), (uint)value);
        Assert.Equal(why, Sc2.Parse(blob, out _));
    }

    [Fact]
    public void TheLongestOwnerAndNameAndAnExactLengthAreTaken()
    {
        Sc2head h = Sc2.Init(new string('o', Sc2.Ownermax), new string('n', Sc2.Namemax));
        Assert.Null(Sc2.SealKey(h, Key(), "x"u8, out byte[] blob));
        Assert.Null(Sc2.Parse(blob, out Sc2head back));
        Assert.Equal((h.Owner, h.Name), (back.Owner, back.Name));
        Assert.Equal("length mismatch (truncated or padded)", Sc2.Parse(blob.Append((byte)0).ToArray(), out _));
        Assert.Equal("length mismatch (truncated or padded)", Sc2.Parse(blob[..^1], out _));
    }

    [Fact]
    public void SealingRefusesAnOwnerNameOrPlaintextTooLong()
    {
        Assert.Equal("owner or name too long", Sc2.SealKey(Sc2.Init(new string('o', Sc2.Ownermax + 1), "f"), Key(), "x"u8, out byte[] blob));
        Assert.Empty(blob);
        Assert.Equal("owner or name too long", Sc2.SealKey(Sc2.Init("o", new string('n', Sc2.Namemax + 1)), Key(), "x"u8, out _));
        Assert.Equal("plaintext too large", Sc2.SealKey(Sc2.Init("o", "f"), Key(), new byte[Sc2.Maxpt + 1], out _));
        Assert.Null(Sc2.SealKey(Sc2.Init("o", "f"), Key(), new byte[Sc2.Maxpt], out blob));
        Assert.Equal(Sc2.Hdrlen + 2 + Sc2.Maxpt + Sc2.Taglen + Sc2.Diglen, blob.Length);
        Assert.Null(Sc2.Parse(blob, out Sc2head h));
        Assert.Equal((uint)Sc2.Maxpt, h.Ptxlen);
    }

    [Theory]
    [InlineData(3u, Sc2.Minkib - 1, 1u, "KDF below the minimum work factor")]
    [InlineData(3u, Sc2.Maxkib + 1, 1u, "KDF above the maximum work factor")]
    [InlineData(0u, Sc2.Minkib, 1u, "invalid KDF parameters")]
    [InlineData(65u, Sc2.Minkib, 1u, "invalid KDF parameters")]
    [InlineData(3u, Sc2.Minkib, 0u, "invalid KDF parameters")]
    [InlineData(3u, Sc2.Minkib, 17u, "invalid KDF parameters")]
    public void TheKdfsBoundsAreRefusedBeforeAnyWork(uint t, uint m, uint p, string why)
    {
        int calls = 0;
        Sc2.Kdf.Value = (_, _, _) => calls++;
        Sc2head h = Sc2.Init("alice", "factotum");
        (h.T, h.M, h.P) = (t, m, p);
        Assert.Equal(why, Sc2.Derive(h, "pw"u8, new byte[Sc2.Keylen]));
        Assert.Equal(why, Sc2.Seal(h, "pw"u8, "x"u8, out byte[] blob));
        Assert.Empty(blob);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(1u, Sc2.Minkib, 1u)]
    [InlineData(64u, Sc2.Maxkib, 16u)]
    public void TheKdfsBoundsThemselvesAreTaken(uint t, uint m, uint p)
    {
        Sc2head seen = null!;
        byte[] password = [];
        Sc2.Kdf.Value = (h, pw, master) =>
        {
            seen = h;
            password = pw.ToArray();
            master.Span.Fill(7);
        };
        Sc2head h = Sc2.Init("alice", "factotum");
        (h.T, h.M, h.P) = (t, m, p);
        byte[] key = new byte[Sc2.Keylen];
        Assert.Null(Sc2.Derive(h, "pw"u8, key));
        Assert.Same(h, seen);
        Assert.Equal("pw"u8.ToArray(), password);

        // The key is BLAKE2b-256 of "secstore2 file" and the master key, every byte of the context.
        Assert.Equal(Blake2b.Hash(32, [.. "secstore2 file"u8, .. Enumerable.Repeat((byte)7, 32)]), key);
    }

    [Fact]
    public void SealingAndOpeningByPasswordGoThroughTheKdf()
    {
        Sc2.Kdf.Value = (h, pw, master) => Blake2b.Hash(32, [.. pw.Span, .. h.Salt]).CopyTo(master);
        Sc2head h = Sc2.Init("alice", "notes");
        h.Salt = Count(Sc2.Saltlen, 1);
        Assert.Null(Sc2.Seal(h, "pw"u8, "hello"u8, out byte[] blob));
        Assert.Null(Sc2.Open(blob, "pw"u8, out byte[] pt, out Sc2head back));
        Assert.Equal("hello"u8.ToArray(), pt);
        Assert.Equal("notes", back.Name);
        Assert.Equal("wrong password or corrupt file", Sc2.Open(blob, "pX"u8, out _, out _));

        blob[0] ^= 1;
        Assert.Equal("not a secstore2 file", Sc2.Open(blob, "pw"u8, out pt, out _));
        Assert.Empty(pt);
    }

    [Fact]
    public void OpeningRefusesAHeaderWhoseKdfIsOutOfBoundsWithoutDeriving()
    {
        int calls = 0;
        Sc2.Kdf.Value = (_, _, _) => calls++;
        Sc2head h = Sc2.Init("alice", "notes");
        h.M = 1024;
        Assert.Null(Sc2.SealKey(h, Key(), "x"u8, out byte[] blob));
        Assert.Equal("KDF below the minimum work factor", Sc2.Open(blob, "pw"u8, out _, out _));
        Assert.Equal(0, calls);
    }

    [Fact]
    public void TwoHeadersShareAKeyOnlyWithTheSameSaltAndParameters()
    {
        Sc2head a = Sc2.Init("alice", "a");
        a.Salt = Count(Sc2.Saltlen, 1);
        Sc2head b = a.Clone();
        b.Name = "b";
        b.Nonce[0] = 9;
        Assert.True(Sc2.SameKdf(a, b));
        Assert.NotSame(a.Salt, b.Salt);
        Assert.NotSame(a.Nonce, b.Nonce);
        Assert.Equal(0, a.Nonce[0]);
        foreach (Action<Sc2head> change in new Action<Sc2head>[] { c => c.T++, c => c.M++, c => c.P++, c => c.Salt[15] ^= 1 })
        {
            Sc2head c = a.Clone();
            change(c);
            Assert.False(Sc2.SameKdf(a, c));
        }
    }

    // Data/sc2/c is alice's store as the C build put it on 9front with the password "c pass".
    // Each file opens with the one key its shared KDF gives, and its digest is the one the C
    // build's digest printed.
    [Fact]
    public void TheCBuildsStoreOpensWithItsDigests()
    {
        Dictionary<string, byte[]> files = Store("c", "c pass", (1, 1));
        Assert.Equal(["empty", "factotum", "notes"], files.Keys.Order());
        Assert.Equal(Factotum, Encoding.ASCII.GetString(files["factotum"]));
        Assert.Equal(Notes, Encoding.ASCII.GetString(files["notes"]));
        Assert.Empty(files["empty"]);
        Assert.Equal("273c5049fb73dcd0483ea89e2b653c6c238219fd6bcbfa4c94b5f67304e6caaf", Hex(Path.Combine(Fixtures, "c", "factotum")));
        Assert.Equal("d01ef56247305e2cff85ab759059a51f420cec551bd6d98446840a94e212e8c0", Hex(Path.Combine(Fixtures, "c", "notes")));
        Assert.Equal("93421f05c506f803f80a29fb094ec9b9e0cb825458c447d04922bf55e7191a7c", Hex(Path.Combine(Fixtures, "c", "empty")));
    }

    // Data/sc2/passwd is such a store, with fogadd put by Fog, after the C build's passwd to
    // "c new" on 9front: every file has the new epoch, revision and KDF, and the old password no
    // longer opens Fog's file.
    [Fact]
    public void TheCBuildsPasswdOverFogsFileOpensWithTheNewPassword()
    {
        Dictionary<string, byte[]> files = Store("passwd", "c new", (2, 2));
        Assert.Equal(["empty", "factotum", "fogadd", "notes"], files.Keys.Order());
        Assert.Equal("written by fog into the c store\n", Encoding.ASCII.GetString(files["fogadd"]));
        Assert.Equal(Factotum, Encoding.ASCII.GetString(files["factotum"]));
        Assert.Equal(Notes, Encoding.ASCII.GetString(files["notes"]));
        Assert.Empty(files["empty"]);

        byte[] blob = File.ReadAllBytes(Path.Combine(Fixtures, "passwd", "fogadd"));
        Assert.Equal("wrong password or corrupt file", Sc2.Open(blob, "c pass"u8, out _, out _));
    }

    [Fact]
    public void ANewHeaderHasTheDefaults()
    {
        Sc2head h = Sc2.Init("alice", "factotum");
        Assert.Equal((3u, 262144u, 1u, 1u, 1u), (h.T, h.M, h.P, h.Epoch, h.Rev));
        Assert.Equal(new byte[Sc2.Saltlen], h.Salt);
        Assert.Equal(new byte[Sc2.Noncelen], h.Nonce);
    }

    // sc2test.c's file: its password, owner and name, epoch 7, revision 3, t=3 m=65536 p=1,
    // salt 0x10.. and nonce 0x40.., with the real Argon2id.
    private static (byte[] Blob, Sc2head H) Frozen()
    {
        Sc2head h = Sc2.Init("alice", "factotum");
        (h.T, h.M, h.P, h.Epoch, h.Rev) = (3, 65536, 1, 7, 3);
        h.Salt = Count(Sc2.Saltlen, 0x10);
        h.Nonce = Count(Sc2.Noncelen, 0x40);
        Assert.Null(Sc2.Seal(h, Encoding.ASCII.GetBytes(Pass), Encoding.ASCII.GetBytes(Plain), out byte[] blob));
        return (blob, h);
    }

    // A fixture store's files by name, opened with the key derived once from the first file's
    // header, after checking every file is alice's, under its own name, with the store's epoch,
    // revision and KDF.
    private static Dictionary<string, byte[]> Store(string dir, string pass, (uint Epoch, uint Rev) want)
    {
        Dictionary<string, byte[]> files = [];
        Sc2head? first = null;
        byte[] key = new byte[Sc2.Keylen];
        foreach (string path in Directory.GetFiles(Path.Combine(Fixtures, dir)))
        {
            byte[] blob = File.ReadAllBytes(path);
            Assert.Null(Sc2.Parse(blob, out Sc2head h));
            Assert.Equal(("alice", Path.GetFileName(path), want.Epoch, want.Rev), (h.Owner, h.Name, h.Epoch, h.Rev));
            if (first is null)
            {
                first = h;
                Assert.Equal((3u, 262144u, 1u), (h.T, h.M, h.P));
                Assert.Null(Sc2.Derive(h, Encoding.ASCII.GetBytes(pass), key));
            }

            Assert.True(Sc2.SameKdf(first, h));
            Assert.Null(Sc2.OpenKey(blob, h, key, out byte[] pt));
            files[h.Name] = pt;
        }

        return files;
    }

    private static string Hex(string path) => Convert.ToHexString(Sc2.Digest(File.ReadAllBytes(path))).ToLowerInvariant();

    private static byte[] Sealed(out Sc2head h)
    {
        h = Sc2.Init("alice", "factotum");
        h.Salt = Count(Sc2.Saltlen, 0x10);
        h.Nonce = Count(Sc2.Noncelen, 0x40);
        Assert.Null(Sc2.SealKey(h, Key(), "a plaintext of more than one block, and then some more"u8, out byte[] blob));
        return blob;
    }

    private static string? OpenWithKey(byte[] blob)
    {
        string? why = Sc2.Parse(blob, out Sc2head h);
        return why ?? Sc2.OpenKey(blob, h, Key(), out _);
    }

    private static byte[] Key() => Count(Sc2.Keylen, 0xa0);

    private static byte[] Count(int n, int from) => Enumerable.Range(from, n).Select(i => (byte)i).ToArray();
}
