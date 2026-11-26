using System.Numerics;
using System.Text;
using NinePSharp.Fog.Commands;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// secstore2's primitives, Monocypher's ported, against answers computed apart from them: the
// published vectors of RFC 7693, RFC 7748, RFC 8439, RFC 9106 and draft-irtf-cfrg-xchacha-03,
// Python's hashlib for BLAKE2b, a Python Poly1305 from its definition and a Python EdDSA from
// RFC 8032, each agreeing with Monocypher 4.0.2 in C, and Monocypher for the Argon2id
// parameters RFC 9106 has no vector for and EdDSA's BLAKE2b, which no RFC has a vector for.
public sealed class MonocypherKnownAnswerTests
{
    private const string Sunscreen = "Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it.";

    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

    private static readonly BigInteger L = BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");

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

    [Theory]
    [InlineData("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4", "e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c", "c3da55379de9c6908e94ea4df28d084f32eccf03491c71f754b4075577a28552")]
    [InlineData("4b66e9d4d1b4673c5ad22691957d6af5c11b6421e0ea01d42ca4169e7918ba0d", "e5210f12786811d3f4b7959d0538ae2c31dbe7106fc03c3efc4cd549c715a493", "95cbde9476e8907d7aade45cb4b873f88b595a68799fa152e6f8f7647aac7957")]
    public void X25519GivesRfc7748sAnswers(string scalar, string u, string want)
    {
        byte[] shared = new byte[32];
        X25519.SharedSecret(shared, Hex(scalar), Hex(u));
        Assert.Equal(want, Lower(shared));
    }

    // RFC 7748's iteration: k and u start at 9, and each round k becomes X25519(k, u) and u the
    // old k.
    [Fact]
    public void X25519GivesRfc7748sAnswersAfterOneAndAThousandRounds()
    {
        byte[] k = new byte[32];
        byte[] u = new byte[32];
        byte[] next = new byte[32];
        k[0] = 9;
        u[0] = 9;
        for (int i = 1; i <= 1000; i++)
        {
            X25519.SharedSecret(next, k, u);
            k.CopyTo(u, 0);
            next.CopyTo(k, 0);
            if (i == 1)
            {
                Assert.Equal("422c8e7a6227d7bca1350b3e2bb7279f7897b87bb6854b783c60e80311ae3079", Lower(k));
            }
        }

        Assert.Equal("684cf59ba83309552800ef566f2f4d3c1c3887c49360e3875f2eb94d99532c51", Lower(k));
    }

    [Fact]
    public void X25519GivesRfc7748sKeysAndTheSameSecretBothWays()
    {
        byte[] alice = Hex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
        byte[] bob = Hex("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb");
        byte[] alicepub = new byte[32];
        byte[] bobpub = new byte[32];
        X25519.PublicKey(alicepub, alice);
        X25519.PublicKey(bobpub, bob);
        Assert.Equal("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a", Lower(alicepub));
        Assert.Equal("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f", Lower(bobpub));

        byte[] ab = new byte[32];
        byte[] ba = new byte[32];
        X25519.SharedSecret(ab, alice, bobpub);
        X25519.SharedSecret(ba, bob, alicepub);
        Assert.Equal("4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742", Lower(ab));
        Assert.Equal(Lower(ab), Lower(ba));
    }

    // Seeds of (7i + 31k + 1) mod 256, as the C build's vectors made them, which a Python EdDSA
    // written from RFC 8032 with BLAKE2b-512 for SHA-512 gave as well.
    [Theory]
    [InlineData(0, "367afe3c5bc4da47ab53f793a636521f3f3087ed0c1d76b7283201af8e144a06")]
    [InlineData(1, "4bd71e98a847f9aa78629454ea5d8d02b47a857b7a57355c783d192965b08c30")]
    [InlineData(2, "f6c57f77e9398188956d377c5fd8660c6b915f82489ce158e401071a1b8552f4")]
    [InlineData(3, "19dfd0202d95cf25634bc4bd5c09634acd820c2946ea333de863f8d33131e7b3")]
    public void EddsaKeyPairGivesTheCBuildsKeyAndWipesTheSeed(int k, string want)
    {
        byte[] seed = Seed(k);
        byte[] first = (byte[])seed.Clone();
        byte[] secret = new byte[64];
        byte[] pub = new byte[32];
        Eddsa.KeyPair(secret, pub, seed);
        Assert.Equal(want, Lower(pub));
        Assert.Equal(Lower(first) + want, Lower(secret));
        Assert.All(seed, b => Assert.Equal(0, b));
    }

    // Messages of (i + k) mod 256, either side of BLAKE2b's 128-byte block.
    [Theory]
    [InlineData(0, 0, "b911721e7710bc39c64a8c4ce9e4c60283fca9ad1a664538335c74cf235928cc8e9127f186ca02957a911642d2662015235ccd9961ce8e864c29c468eff9620c")]
    [InlineData(0, 1, "8536866c9da3b24fb3341ebcaebd57a3a9e007f2aa9a468c2151468982dc95f2811a66fae8930715ffec530f04324fe8ea35d2edba8f838870b5581dd808dd05")]
    [InlineData(0, 3, "5ba1a8e6886f8382573b93201f55c1118d430c260d678e74634ca5b87060d07a99f1c1ea41fe96caf15e8152be54b3fb3f2939a56fe12004b1220c35515cce0a")]
    [InlineData(0, 64, "de50319da1d356276e9edec2e81ab22e4d7dddb2f33283da5865c118a7e1aadaa63624935afa3cc0519ad987a04317348bb520918e8c3dfee1adcd0aa5aa5404")]
    [InlineData(0, 127, "6632f01ce7fde0b63803c9159a62a73a1ce4841b53bddd5037b24c5a02551e84e277136bda82c862058eceaa4f2518d6fc52ae24932f12e68069bd6b4c452808")]
    [InlineData(0, 128, "7ead6cf80accc9b1f290cd4a617c3ebdef4567391659f20bfc9138c5bf77e806cb8baff210c23bb05c2f657090d6e036c6a441361ffac9edfb514868100aac0a")]
    [InlineData(0, 129, "d14273a9c27697afae4b353d23a97dc0a7fb94c1a608ef7cfd70d34437aca3f5db4aa1c71d6a1820a71fcd974e8f14c8ba8ff9febe6688526d5115be07672b0b")]
    [InlineData(0, 255, "f659a465a74c4d809d248e0550253e50840b1eee8ab391e0a4919a7f60221b1f827fd32036e700512500787de6fccc1505709a20602ba1beb149c1364e69b704")]
    [InlineData(1, 0, "eb586ec3f9aea78459c6ecdfce947a01211c989c49458909a422a0987a89be58fcf502c3dfdaade77f827ecb91beefc1309513d4c8299ef1159d195afbc29a02")]
    [InlineData(1, 128, "9a539c9e02b6e2c14eaa8b6001c153bc8d8336ce9b3873b2f5a83c151a2f1ffc4ef109caee6369cc20ad5dfafaff1de74f09f0546d73c59877e13300bd66e30f")]
    [InlineData(1, 255, "45d2be5ee7d509f0501d3116ef4aa6fcd057ee7c1d2584ddacf67fa6987a57d6dd9577bdb47202b6d9c91e792f7e6d58ff86a3313e87f7f7e587ea4bf3fe8b02")]
    [InlineData(2, 3, "c8575344be614941ae05cb9306a546ab81e73c22d20cadfc6c53548096bd56f59e2f990c0c590d7dc87d49632719e63870c33c25d66cee058038c0aeaa44460a")]
    [InlineData(2, 64, "a54454d29fb3ff38cb6ebb778b7d0e7f72e5286f4301dea5758690f904a031b754978849f4b5b87ba6586b62fd94e2003c5f24d045022609402a23e592360c0b")]
    [InlineData(2, 129, "921a75ce1651349cb5b737ba96d58c2b7d765f14924c87de9b9d7c980e3525c615a02f3f37ee83d1a46342b1ad8b20cb06645450b356d9f45daee9b048a1be04")]
    [InlineData(3, 1, "d959c56f501f53f0d12b31aaab74f9f2a058996c035ba516e74f64b0c0368936bd2e72c90df51d5b56c492144e6ed53be02548e88a37e545419cf112d54e1f0e")]
    [InlineData(3, 127, "de8892d835af07e371d7cd7af8c44524f3e07a08f7e2ac0eec58b7fc1267cdd164349c0629ab2edcbea1226dd23e2c9fe52b6f48925893543e2b1cb176867404")]
    [InlineData(3, 255, "5ef284e78a311cb659fdd3104ffd6ba771386acd8a4a5db9eb271c7df1c11aa9fbf1b62ec5a76205fbe6f6fcf969362e30765e12814ae4858480d7d6fd6a2701")]
    public void EddsaSignsAsTheCBuildDoesAndChecksWhatItSigned(int k, int length, string want)
    {
        byte[] secret = new byte[64];
        byte[] pub = new byte[32];
        Eddsa.KeyPair(secret, pub, Seed(k));
        byte[] message = Count(length, k);
        byte[] sig = new byte[64];
        Eddsa.Sign(sig, secret, message);
        Assert.Equal(want, Lower(sig));
        Assert.True(Eddsa.Check(sig, pub, message));
    }

    [Theory]
    [InlineData("message")]
    [InlineData("R")]
    [InlineData("S")]
    [InlineData("key")]
    public void EddsaRefusesAnythingChanged(string what)
    {
        byte[] secret = new byte[64];
        byte[] pub = new byte[32];
        Eddsa.KeyPair(secret, pub, Seed(0));
        byte[] message = Count(129);
        byte[] sig = new byte[64];
        Eddsa.Sign(sig, secret, message);
        switch (what)
        {
            case "message":
                message[100] ^= 1;
                break;
            case "R":
                sig[5] ^= 1;
                break;
            case "S":
                sig[40] ^= 1;
                break;
            default:
                pub[0] ^= 2;
                break;
        }

        Assert.False(Eddsa.Check(sig, pub, message));
    }

    // S and S + L are the same scalar; the check takes only S below L, so a signature cannot be
    // made into another one that also checks.
    [Fact]
    public void EddsaRefusesSAboveL()
    {
        byte[] secret = new byte[64];
        byte[] pub = new byte[32];
        Eddsa.KeyPair(secret, pub, Seed(0));
        byte[] message = Count(3);
        byte[] sig = new byte[64];
        Eddsa.Sign(sig, secret, message);
        BigInteger l = new(Hex("edd3f55c1a631258d69cf7a2def9de1400000000000000000000000000000010"), isUnsigned: true);
        BigInteger s = new BigInteger(sig.AsSpan(32), isUnsigned: true) + l;
        s.TryWriteBytes(sig.AsSpan(32), out _, isUnsigned: true);
        Assert.False(Eddsa.Check(sig, pub, message));
    }

    // y = 2 has no x on the curve, as a key or as R.
    [Fact]
    public void EddsaRefusesAKeyOrROffTheCurve()
    {
        byte[] secret = new byte[64];
        byte[] pub = new byte[32];
        Eddsa.KeyPair(secret, pub, Seed(0));
        byte[] message = Count(3);
        byte[] sig = new byte[64];
        Eddsa.Sign(sig, secret, message);
        byte[] off = new byte[32];
        off[0] = 2;
        Assert.False(Eddsa.Check(sig, off, message));
        off.CopyTo(sig, 0);
        Assert.False(Eddsa.Check(sig, pub, message));
    }

    // A key with a point of order 8 added, signing a message whose h is odd: [S]B - [h]A - R is
    // that point times -h, which eight times over is zero and four times over is not. Monocypher
    // in C takes it, as its check multiplies by eight; a Python EdDSA made it.
    [Fact]
    public void EddsaChecksEightTimesTheDifferenceAsMonocypherDoes()
    {
        Assert.True(Eddsa.Check(
            Hex("05ebcb7f2990582f7ebb59afe674747dce974d5a595440c50987b3f00f51642229db78994fef8312c4fbb8495da8fbcf6b5947f95d386d068b0bdd790bbd7503"),
            Hex("714df50c2db6186e7509e81897efccfc1dec534eb5e6463221db3deead297afb"),
            [7]));
    }

    // A number read and written back is the number modulo p, an encoding from p up to 2^255 - 1
    // with p taken off.
    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("19")]
    [InlineData("p-2")]
    [InlineData("p-1")]
    [InlineData("p")]
    [InlineData("p+1")]
    [InlineData("p+18")]
    [InlineData("2^254-1")]
    [InlineData("2^254")]
    public void Fe25519WritesWhatItReadsModuloP(string what)
    {
        BigInteger n = Number(what);
        Fe f = default;
        Fe25519.FromBytes(ref f, Encode(n));
        byte[] s = new byte[32];
        Fe25519.ToBytes(s, f);
        Assert.Equal(Lower(Encode(n % P)), Lower(s));
    }

    // A sum's limbs are left loose, its top one near 2^25; written out, a sum just below p or
    // just above -p is still the number modulo p.
    [Theory]
    [InlineData("2^254-1", "2^254-19")]
    [InlineData("2^254-1", "2^254-20")]
    [InlineData("2^254-10", "2^254-10")]
    [InlineData("2^254-1", "2^254-1000000")]
    public void Fe25519WritesALooseSumNearPModuloP(string first, string second)
    {
        BigInteger a = Number(first), b = Number(second);
        Fe fa = default, fb = default, sum = default, neg = default;
        Fe25519.FromBytes(ref fa, Encode(a));
        Fe25519.FromBytes(ref fb, Encode(b));
        Fe25519.Add(ref sum, fa, fb);
        Fe25519.Neg(ref neg, sum);
        byte[] s = new byte[32];
        Fe25519.ToBytes(s, sum);
        Assert.Equal(Lower(Encode((a + b) % P)), Lower(s));
        Fe25519.ToBytes(s, neg);
        Assert.Equal(Lower(Encode((P - ((a + b) % P)) % P)), Lower(s));
    }

    // Invsqrt gives sqrt(1/x) for a square and sqrt(sqrt(-1)/x) for a non-square, the sign not
    // chosen, so its square times x is 1 or sqrt(-1); it answers 1 for a square or zero.
    [Theory]
    [InlineData(4, 1)]
    [InlineData(9, 1)]
    [InlineData(2, 0)]
    [InlineData(7, 0)]
    [InlineData(8, 0)]
    [InlineData(19, 0)]
    public void Fe25519InvsqrtGivesARootOfOneOrSqrtm1OverX(int x, int square)
    {
        Fe fx = default, isr = default, check = default;
        Fe25519.FromBytes(ref fx, Encode(x));
        Assert.Equal(square, Fe25519.Invsqrt(ref isr, fx));
        Fe25519.Sq(ref check, isr);
        Fe25519.Mul(ref check, check, fx);
        byte[] got = new byte[32];
        byte[] want = new byte[32];
        Fe25519.ToBytes(got, check);
        Fe25519.ToBytes(want, square == 1 ? Fe25519.One : Fe25519.Sqrtm1);
        Assert.Equal(Lower(want), Lower(got));
    }

    [Fact]
    public void Fe25519InvsqrtOfZeroIsZeroAndAnswersOne()
    {
        Fe zero = default, isr = default;
        Assert.Equal(1, Fe25519.Invsqrt(ref isr, zero));
        byte[] s = new byte[32];
        Fe25519.ToBytes(s, isr);
        Assert.All(s, b => Assert.Equal(0, b));
    }

    // ModL is BigInteger's remainder by L, L itself and the numbers just above it included, where
    // Barrett's estimate falls one short and L must be taken off at the end.
    [Theory]
    [InlineData("L")]
    [InlineData("L+5")]
    [InlineData("2L-1")]
    [InlineData("2^252")]
    [InlineData("2^512-1")]
    [InlineData("L*2^256")]
    [InlineData("L*2^256+L-1")]
    public void EddsaModLGivesTheRemainderByL(string what)
    {
        BigInteger x = Number(what);
        Span<uint> words = stackalloc uint[16];
        byte[] bytes = new byte[64];
        x.TryWriteBytes(bytes, out _, isUnsigned: true);
        for (int i = 0; i < 16; i++)
        {
            words[i] = BitConverter.ToUInt32(bytes, 4 * i);
        }

        byte[] reduced = new byte[32];
        Eddsa.ModL(reduced, words);
        Assert.Equal(Lower(Encode(x % L)), Lower(reduced));
    }

    // A y whose x^2 = (y^2 - 1) / (d*y^2 + 1) is not a square names no point and is refused;
    // one whose x^2 is a square is taken.
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(7, false)]
    [InlineData(8, false)]
    [InlineData(11, false)]
    public void EddsaFromBytesNegRefusesAYOffTheCurve(int y, bool onCurve)
    {
        Ge h = default;
        Assert.Equal(onCurve, Eddsa.FromBytesNeg(ref h, Encode(y)) == 0);
    }

    // A scalar's sliding window opens at its top bit plus one, at 1 for zero, as Monocypher's
    // slide_init has it, and the digits its steps give, each doubled down to bit 0, make the
    // scalar, whether stepping starts there or at bit 253 as a longer scalar beside it would.
    [Theory]
    [InlineData("0", 1)]
    [InlineData("1", 1)]
    [InlineData("2", 2)]
    [InlineData("7", 3)]
    [InlineData("2^252", 253)]
    [InlineData("2^252+1", 253)]
    [InlineData("L-1", 253)]
    [InlineData("2^251-1", 251)]
    [InlineData("2^200+2^100+3", 201)]
    public void EddsaSlideOpensAtTheTopBitAndMakesTheScalar(string what, int nextCheck)
    {
        BigInteger n = Number(what);
        byte[] scalar = Encode(n);
        foreach (int width in new[] { 3, 5 })
        {
            Assert.Equal(nextCheck, new Eddsa.Slide(scalar).NextCheck);
            foreach (int start in new[] { nextCheck, 253 })
            {
                var slide = new Eddsa.Slide(scalar);
                BigInteger sum = 0;
                for (int at = start; at >= 0; at--)
                {
                    sum = (sum * 2) + slide.Step(width, at, scalar);
                }

                Assert.Equal(n, sum);
            }
        }
    }

    // "p", "L", "2^k" and integers, joined by + and -, and one * or a leading 2 before L.
    private static BigInteger Number(string what)
    {
        BigInteger Term(string t) => t switch
        {
            "p" => P,
            "L" => L,
            "2L" => 2 * L,
            _ when t.StartsWith("2^", StringComparison.Ordinal) => BigInteger.Pow(2, int.Parse(t[2..], System.Globalization.CultureInfo.InvariantCulture)),
            _ when t.Contains('*', StringComparison.Ordinal) => t.Split('*').Select(Term).Aggregate(BigInteger.One, (x, y) => x * y),
            _ => BigInteger.Parse(t, System.Globalization.CultureInfo.InvariantCulture),
        };

        BigInteger n = 0;
        int sign = 1;
        int from = 0;
        for (int i = 0; i <= what.Length; i++)
        {
            if (i == what.Length || (i > 0 && (what[i] == '+' || what[i] == '-')))
            {
                n += sign * Term(what[from..i]);
                if (i < what.Length)
                {
                    sign = what[i] == '+' ? 1 : -1;
                }

                from = i + 1;
            }
        }

        return n;
    }

    private static byte[] Encode(BigInteger n)
    {
        byte[] s = new byte[32];
        n.TryWriteBytes(s, out _, isUnsigned: true);
        return s;
    }

    private static byte[] Seed(int k) => Enumerable.Range(0, 32).Select(i => (byte)((i * 7) + (k * 31) + 1)).ToArray();

    private static byte[] Hex(string s) => Convert.FromHexString(s);

    private static byte[] Count(int n, int from = 0) => Enumerable.Range(from, n).Select(i => (byte)i).ToArray();

    private static string Lower(ReadOnlySpan<byte> b) => Convert.ToHexString(b).ToLowerInvariant();
}
