using System.Text;
using NinePSharp.Fog.Commands;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// secstore2's primitives, Monocypher's ported, against answers computed apart from them: the
// published vectors of RFC 7693, RFC 8439, RFC 9106 and draft-irtf-cfrg-xchacha-03, Python's
// hashlib for BLAKE2b and a Python Poly1305 from its definition, each agreeing with Monocypher
// 4.0.2 in C, and Monocypher for the Argon2id parameters RFC 9106 has no vector for.
public sealed class MonocypherKnownAnswerTests
{
    private const string Sunscreen = "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it.";

    [Fact]
    public void Blake2bGivesRfc7693sAnswerForAbc()
    {
        Assert.Equal(
            "ba80a53f981c4d0d6a2797b69f12f6e94c212f14685ac4b74b12bb6fdbffa2d17d87c5392aab792dc252d5de4533cc9518d38aa8dbf1925ab92386edd4009923",
            Lower(Blake2b.Hash(64, "abc"u8)));
    }

    [Theory]
    [InlineData(0, "0e5751c026e543b2e8ab2eb06099daa1d1e5df47778f7787faab45cdf12fe3a8")]
    [InlineData(1, "03170a2e7597b7b7e3d84c05391d139a62b157e78786d8c082f29dcf4c111314")]
    [InlineData(127, "f2fe67ff342e21b8f45e8f2e0bcd1d9243245d50ee6c78042e9c491388791c72")]
    [InlineData(128, "c3582f71ebb2be66fa5dd750f80baae97554f3b015663c8be377cfcb2488c1d1")]
    [InlineData(129, "f7f3c46ba2564ff4c4c162da1f5b605f9f1c4aa6a20652a9f9a337c1a2f5b9c9")]
    [InlineData(255, "1d0850ee9bca0abc9601e9deabe1418fedec2fb6ac4150bd5302d2430f9be943")]
    [InlineData(256, "39a7eb9fedc19aabc83425c6755dd90e6f9d0c804964a1f4aaeea3b9fb599835")]
    [InlineData(1000, "c636324d47d89f2b2434dc2c994100663fbbaea880ff020fc5de89dd0f77a1ec")]
    public void Blake2b256GivesHashlibsAnswersEitherSideOfABlock(int length, string want)
    {
        Assert.Equal(want, Lower(Blake2b.Hash(32, Count(length))));
    }

    [Fact]
    public void Blake2bTakesAKeyAsItsFirstBlock()
    {
        Assert.Equal(
            "06bbc3dedf13a31139498655251b7588ccd3bb5aaa071b2d44d8e0a04095579ed590fbfdcf941f4370ce5ce623624e7a76d33e7a8109dcda9b57d72f8f8efa51",
            Lower(Blake2b.Hash(64, "abc"u8, Count(64))));
        Assert.Equal(
            "818d7194cdf709dc1215d39f36e5fa709e99807e947ea71573d7ab07bd2d4b0d",
            Lower(Blake2b.Hash(32, Count(200), "secret key"u8)));
    }

    [Fact]
    public void Blake2bOfOneByteIsItsOwnHashNotATruncation()
    {
        Assert.Equal("6b", Lower(Blake2b.Hash(1, "abc"u8)));
    }

    [Fact]
    public void Blake2bGivesTheSameHashWhateverPiecesItIsFedIn()
    {
        byte[] m = Count(1000);
        foreach (int piece in new[] { 1, 7, 128, 129, 300 })
        {
            var b = new Blake2b(32);
            for (int at = 0; at < m.Length; at += piece)
            {
                b.Update(m.AsSpan(at, Math.Min(piece, m.Length - at)));
            }

            byte[] h = new byte[32];
            b.Final(h);
            Assert.Equal("c636324d47d89f2b2434dc2c994100663fbbaea880ff020fc5de89dd0f77a1ec", Lower(h));
        }
    }

    [Fact]
    public void Blake2bRefusesSizesOutsideOneTo64AndKeysOver64()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Blake2b(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Blake2b(65));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Blake2b(32, new byte[65]));
        Assert.Equal(64, Blake2b.Hash(64, "x"u8, new byte[64]).Length);
    }

    [Fact]
    public void ChachaGivesRfc8439sBlock()
    {
        // Section 2.3.2's nonce 000000090000004a00000000 with counter 1 is the 64-bit counter
        // 0x0900000000000001 and the 8-byte nonce 0000004a00000000.
        byte[] block = new byte[64];
        Chacha20.Djb(block, Count(32), Hex("0000004a00000000"), 0x0900000000000001);
        Assert.Equal(
            "10f1e7e4d13b5915500fdd1fa32071c4c7d1f4c733c068030422aa9ac3d46c4ed2826446079faa0914c2d705d98b02a2b5129cd1de164eb9cbd083e8a2503c4e",
            Lower(block));
    }

    [Fact]
    public void ChachaGivesRfc8439sEncryption()
    {
        byte[] text = Encoding.ASCII.GetBytes(Sunscreen);
        Chacha20.Djb(text, Count(32), Hex("0000004a00000000"), 1);
        Assert.Equal(
            "6e2e359a2568f98041ba0728dd0d6981e97e7aec1d4360c20a27afccfd9fae0bf91b65c5524733ab8f593dabcd62b3571639d624e65152ab8f530c359f0861d807ca0dbf500d6a6156a38e088a22b65e52bc514d16ccf806818ce91ab77937365af90bbf74a35be6b40b8eedf2785e42874d",
            Lower(text));
    }

    [Fact]
    public void ChachasCounterCarriesIntoItsHighWord()
    {
        byte[] stream = new byte[192];
        Chacha20.Djb(stream, Count(32), Count(8, 1), 0xffffffff);
        Assert.Equal(
            "3b6550a12f42a6bc3c696dfa385e898f5db8bb3d08902ae6a37d320cf856254c28bf3490780956d9131f7b5b0d4005a5f1264332bbf464b45fcc4bcb6d5f6c4304220a5961510e72677e0d3339946e4f9592160ac17cef9e822009b7d5488b50c2a0fcefdb8209f9443b3ed9d85308cf1d546c9f08b31b81e9ad5cd8f5a039eeaa3b072ef6d6d1e5fde377404d08f8e1bfcee49eb8622bb86c2db6139c428e9452a788a9c62bbcee8d2939245db7458b7e18fa8fdf35a8df7b5351db8a806ac8",
            Lower(stream));
        byte[] high = new byte[64];
        Chacha20.Djb(high, Count(32), Count(8, 1), 0x100000000);
        Assert.Equal(stream.AsSpan(64, 64).ToArray(), high);
    }

    [Fact]
    public void HchachaGivesTheDraftsAnswer()
    {
        byte[] output = new byte[32];
        Chacha20.H(output, Count(32), Hex("000000090000004a0000000031415927"));
        Assert.Equal("82413b4227b27bfed30e42508a877d73a0f9e4d58a74a853c12ec41326d3ecdc", Lower(output));
    }

    [Theory]
    [InlineData("85d6be7857556d337f4452fe42d506a80103808afb0db2fd4abff6af4149f51b", "43727970746f6772617068696320466f72756d2052657365617263682047726f7570", "a8061dc1305136c6c22b8baf0c0127a9")]
    [InlineData("0200000000000000000000000000000000000000000000000000000000000000", "ffffffffffffffffffffffffffffffff", "03000000000000000000000000000000")]
    [InlineData("02000000000000000000000000000000ffffffffffffffffffffffffffffffff", "02000000000000000000000000000000", "03000000000000000000000000000000")]
    [InlineData("0100000000000000000000000000000000000000000000000000000000000000", "fffffffffffffffffffffffffffffffff0ffffffffffffffffffffffffffffff11000000000000000000000000000000", "05000000000000000000000000000000")]
    [InlineData("0100000000000000000000000000000000000000000000000000000000000000", "fffffffffffffffffffffffffffffffffbfefefefefefefefefefefefefefefe01010101010101010101010101010101", "00000000000000000000000000000000")]
    [InlineData("0200000000000000000000000000000000000000000000000000000000000000", "fdffffffffffffffffffffffffffffff", "faffffffffffffffffffffffffffffff")]
    [InlineData("0100000000000000040000000000000000000000000000000000000000000000", "e33594d7505e43b900000000000000003394d7505e4379cd01000000000000000000000000000000000000000000000001000000000000000000000000000000", "14000000000000005500000000000000")]
    [InlineData("0100000000000000040000000000000000000000000000000000000000000000", "e33594d7505e43b900000000000000003394d7505e4379cd010000000000000000000000000000000000000000000000", "13000000000000000000000000000000")]
    public void Poly1305GivesRfc8439sAnswersAndItsEdgeCases(string key, string message, string tag)
    {
        byte[] mac = new byte[16];
        Poly1305.Mac(mac, Hex(message), Hex(key));
        Assert.Equal(tag, Lower(mac));
    }

    [Fact]
    public void Poly1305OfAPartBlockPadsItWithItsOneAfterIt()
    {
        byte[] whole = new byte[16];
        Poly1305.Mac(whole, Count(100), Count(32));
        Assert.Equal("2c48db4b08964d7e67950fbd89760c4d", Lower(whole));

        var p = new Poly1305(Count(32));
        p.Update(Count(100)[..33]);
        p.Update(Count(100)[33..]);
        byte[] pieces = new byte[16];
        p.Final(pieces);
        Assert.Equal(whole, pieces);
    }

    [Fact]
    public void AeadGivesTheDraftsAnswer()
    {
        byte[] plain = Encoding.ASCII.GetBytes(Sunscreen);
        byte[] cipher = new byte[plain.Length];
        byte[] mac = new byte[16];
        Aead.Lock(cipher, mac, Count(32, 0x80), Count(24, 0x40), Hex("50515253c0c1c2c3c4c5c6c7"), plain);
        Assert.Equal(
            "bd6d179d3e83d43b9576579493c0e939572a1700252bfaccbed2902c21396cbb731c7f1b0b4aa6440bf3a82f4eda7e39ae64c6708c54c216cb96b72e1213b4522f8c9ba40db5d945b11b69b982c1bb9e3f3fac2bc369488f76b2383565d3fff921f9664c97637da9768812f615c68b13b52e",
            Lower(cipher));
        Assert.Equal("c0875924c1c7987947deafd8780acf49", Lower(mac));

        byte[] back = new byte[plain.Length];
        Assert.True(Aead.Unlock(back, mac, Count(32, 0x80), Count(24, 0x40), Hex("50515253c0c1c2c3c4c5c6c7"), cipher));
        Assert.Equal(plain, back);
    }

    [Fact]
    public void AeadPadsNothingForWholeBlocksAndCoversAnEmptyText()
    {
        byte[] mac = new byte[16];
        Aead.Lock([], mac, Count(32, 0x80), Count(24, 0x40), Count(16), []);
        Assert.Equal("c93cf937df26dee4a75c3881bf65d4b8", Lower(mac));
        Assert.True(Aead.Unlock([], mac, Count(32, 0x80), Count(24, 0x40), Count(16), []));

        byte[] cipher = new byte[64];
        Aead.Lock(cipher, mac, Count(32, 0x80), Count(24, 0x40), [], Count(64));
        Assert.Equal(
            "f10d71f75ff5f25df31b7dd8faa3935a2256607d11518afbd2a3ef175e4813d7201d325e0f48b95a19facb6242be7075f1209827980e924796ddad6c415baa02",
            Lower(cipher));
        Assert.Equal("75fa4928889db24e28d3123ca91e34c0", Lower(mac));
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("cipher")]
    [InlineData("ad")]
    [InlineData("nonce")]
    [InlineData("key")]
    public void AeadRefusesAnythingChangedAndLeavesThePlainTextAlone(string what)
    {
        byte[] key = Count(32, 0x80), nonce = Count(24, 0x40), ad = Count(12), plain = Count(70);
        byte[] cipher = new byte[70], mac = new byte[16];
        Aead.Lock(cipher, mac, key, nonce, ad, plain);
        byte[] changed = what switch
        {
            "tag" => mac,
            "cipher" => cipher,
            "ad" => ad,
            "nonce" => nonce,
            _ => key,
        };
        changed[changed.Length - 1] ^= 1;

        byte[] back = Enumerable.Repeat((byte)0xaa, 70).ToArray();
        Assert.False(Aead.Unlock(back, mac, key, nonce, ad, cipher));
        Assert.All(back, b => Assert.Equal(0xaa, b));
    }

    [Fact]
    public void Argon2idGivesRfc9106sAnswer()
    {
        byte[] hash = new byte[32];
        Argon2.Argon2id(hash, Enumerable.Repeat((byte)1, 32).ToArray(), Enumerable.Repeat((byte)2, 16).ToArray(), 32, 3, 4, Enumerable.Repeat((byte)3, 8).ToArray(), Enumerable.Repeat((byte)4, 12).ToArray());
        Assert.Equal("0d640df58d78766c08c037a34a8b53c9d01ef0452d75b65eb52520e96b01e659", Lower(hash));
    }

    [Theory]
    [InlineData(8u, 1u, 1u, "password", "somesalt", "f137f8e186a403a679ccd0606e5ab5dcdafe43c1640855ac8c6e33e9bd63eeb3")]
    [InlineData(37u, 2u, 2u, "password", "somesalt", "111641b1fe9e803c0dd550de57b83e1dcf7604605fdffd7d4d8daa3544bdffdc")]
    [InlineData(64u, 3u, 1u, "pw", "0123456789abcdef", "ef88fad31dffd873798310e3db0d4e4008fbd8f6a98f900015e667c38440b517a7986cdbd573f8a1a5fcc54a673cadeb87f7d5d8b85e99790f56168531590fbf")]
    [InlineData(16u, 1u, 1u, "pw", "0123456789abcdef", "293480d2df3a2bd34dc702f46e56bababd7b462a26c64e0f83d7c9badd1af7d66a6cb4e8cc5a84a012b4a8f7ad27fcebfc9e17f0abb458bee1c0d55fb948258ef1664e4b4770d7fc862fc82e73731aabe0994cecb32f7eb1b6ca4d5ac0c84e1f117389d2")]
    public void Argon2idGivesMonocyphersAnswersWithoutExtras(uint blocks, uint passes, uint lanes, string pass, string salt, string want)
    {
        byte[] hash = new byte[want.Length / 2];
        Argon2.Argon2id(hash, Encoding.ASCII.GetBytes(pass), Encoding.ASCII.GetBytes(salt), blocks, passes, lanes);
        Assert.Equal(want, Lower(hash));
    }

    [Fact]
    public void Argon2idOver64MiBGivesMonocyphersAnswer()
    {
        byte[] hash = new byte[32];
        Argon2.Argon2id(hash, "correct horse battery staple"u8, "salt-sixteen-byt"u8, 65536, 3, 1);
        Assert.Equal("e0cd68e5b61880dda81e10b060474ce93d6ff15a5a8e2025582320939449a9d0", Lower(hash));
    }

    [Fact]
    public void Argon2idRefusesParametersItCannotRunWith()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Argon2.Argon2id(new byte[3], "p"u8, "saltsalt"u8, 8, 1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Argon2.Argon2id(new byte[32], "p"u8, "saltsalt"u8, 8, 0, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Argon2.Argon2id(new byte[32], "p"u8, "saltsalt"u8, 8, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Argon2.Argon2id(new byte[32], "p"u8, "saltsalt"u8, 15, 1, 2));
        Argon2.Argon2id(new byte[4], "p"u8, "saltsalt"u8, 16, 1, 2);
    }

    private static byte[] Hex(string s) => Convert.FromHexString(s);

    private static byte[] Count(int n, int from = 0) => Enumerable.Range(from, n).Select(i => (byte)i).ToArray();

    private static string Lower(ReadOnlySpan<byte> b) => Convert.ToHexString(b).ToLowerInvariant();
}
