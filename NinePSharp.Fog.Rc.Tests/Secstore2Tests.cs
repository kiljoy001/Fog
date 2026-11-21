using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Kernel.Tests.Support;
using NinePSharp.Fog.Rc.Tests.Steps;
using NinePSharp.Fog.Rc.Tests.Support;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using NinePSharp.Server.FileSystem;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// auth/secstore2's arguments, its store's limits and its failures, run as Secstore2.feature's
// scenarios run it, with the quick KDF of Secstore2Steps.
public sealed class Secstore2Tests : IAsyncLifetime
{
    private const string Root = "/tmp/sc2";
    private const string Dir = "/tmp/sc2/glenda";

    private const string Usage =
        "usage: secstore2 [-d root] [-u user] [-P pass] [-N newpass] [-e epoch] cmd [name]\n" +
        "  list                 list files and metadata\n" +
        "  get name             decrypt a file to stdout\n" +
        "  put name             encrypt stdin into a file (store's password)\n" +
        "  verify name          decrypt and check a file\n" +
        "  digest name          print the BLAKE2b-256 digest\n" +
        "  passwd               re-encrypt every file with a new password\n" +
        "  init                 create the store directories\n" +
        "passwords are prompted for; -P and -N are for scripts\n";

    private SecstoreHarness h = null!;

    public async Task InitializeAsync() => h = await SecstoreHarness.StartAsync();

    public async Task DisposeAsync()
    {
        Sc2.Kdf.Value = null;
        await h.DisposeAsync();
    }

    [Theory]
    [InlineData]
    [InlineData("-x", "list")]
    [InlineData("-d")]
    [InlineData("-d", Root, "frob", "name")]
    [InlineData("-d", Root, "get")]
    [InlineData("-d", Root, "put", "")]
    [InlineData("-d", Root, "-")]
    public async Task ArgumentsItCannotTakeGetItsUsage(params string[] args)
    {
        Assert.Equal((Usage, "error"), await h.RunAsync(string.Empty, ["auth/secstore2", .. args]));
    }

    [Fact]
    public async Task InitMakesTheStoresDirectoriesAndAPathsMissingParts()
    {
        Assert.Equal((string.Empty, string.Empty), await RunAsync(string.Empty, "-d", "/tmp/a/b", "init"));
        foreach (string d in new[] { "/tmp/a", "/tmp/a/b", "/tmp/a/b/glenda" })
        {
            Stat s = await h.Init.StatAsync(d);
            Assert.NotEqual(0u, s.Mode & (uint)NinePConstants.FileMode9P.DMDIR);
            Assert.Equal(0b111_000_000u, s.Mode & 0b111_111_111);
        }
    }

    [Fact]
    public async Task TheRootIsHomesLibSecstore2OrTmpsWithoutAHome()
    {
        Assert.Equal(string.Empty, (await h.RunAsync(string.Empty, "auth/secstore2", "init")).Status);
        Assert.True(await h.ExistsAsync("/tmp/lib/secstore2/glenda"));
        await h.MkdirAsync("/usr");
        await h.MkdirAsync("/usr/glenda");
        await h.WriteFileAsync("/env/home", "/usr/glenda"u8.ToArray());
        Assert.Equal(string.Empty, (await h.RunAsync(string.Empty, "auth/secstore2", "init")).Status);
        Assert.True(await h.ExistsAsync("/usr/glenda/lib/secstore2/glenda"));
    }

    [Fact]
    public async Task TheUserIsTheFlagsThenSc2UsersThenDevUsers()
    {
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "-u", "alice", "init")).Status);
        Assert.True(await h.ExistsAsync($"{Root}/alice"));
        await h.WriteFileAsync("/env/SC2_USER", "bob"u8.ToArray());
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "init")).Status);
        Assert.True(await h.ExistsAsync($"{Root}/bob"));
        await h.WriteFileAsync("/env/SC2_USER", []);
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "init")).Status);
        Assert.True(await h.ExistsAsync(Dir));
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", "pw", "put", "f")).Status);
        Assert.Contains("glenda", Encoding.UTF8.GetString(await h.BytesAsync($"{Dir}/f")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "glenda", "secstore2: empty store root or user\n")]
    [InlineData(Root, "", "secstore2: empty store root or user\n")]
    [InlineData("/tmp/r", "u", "secstore2: store root or user too long\n")]
    [InlineData(Root, "u", "secstore2: store root or user too long\n")]
    public async Task ARootOrUserItCannotHoldIsRefused(string root, string user, string message)
    {
        if (root == "/tmp/r")
        {
            root = $"/tmp/{new string('r', 1019)}";
        }
        else if (user == "u")
        {
            user = new string('u', Sc2.Ownermax + 1);
        }

        Assert.Equal((message, "error"), await RunAsync(string.Empty, "-d", root, "-u", user, "init"));
    }

    [Fact]
    public async Task TheLongestRootAndUserAreTaken()
    {
        string root = $"/tmp/{new string('r', 1018)}";
        string user = new string('u', Sc2.Ownermax);
        Assert.Equal((string.Empty, string.Empty), await RunAsync(string.Empty, "-d", root, "-u", user, "init"));
    }

    [Fact]
    public async Task ARootUnderAFileCannotBeMade()
    {
        await h.WriteFileAsync("/tmp/afile", "kept"u8.ToArray());
        Assert.Equal(("secstore2: cannot create directory\n", "error"), await RunAsync(string.Empty, "-d", "/tmp/afile/x", "init"));
        Assert.Equal(("secstore2: cannot create directory\n", "error"), await RunAsync(string.Empty, "-d", "/tmp", "-u", "afile", "init"));

        // A create over the file would have truncated it.
        Assert.Equal("kept", await h.FileAsync("/tmp/afile"));

        // Nor can one be made where its parent cannot be written.
        await h.MkdirAsync("/tmp/ro");
        await h.Init.WStatAsync("/tmp/ro", Mode((uint)NinePConstants.FileMode9P.DMDIR | 0b101_000_000));
        Assert.Equal(("secstore2: cannot create directory\n", "error"), await RunAsync(string.Empty, "-d", "/tmp/ro/x", "init"));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData(".hidden")]
    [InlineData("a b")]
    [InlineData("a/b")]
    [InlineData("é")]
    public async Task ANameOutsideTheAlphabetIsRefused(string name)
    {
        Assert.Equal(($"secstore2: {name}: invalid store file name\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "get", name));
    }

    [Fact]
    public async Task ANameOfEveryLetterTheAlphabetHasIsTaken()
    {
        string name = "azAZ09._-";
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", "pw", "put", name)).Status);
        Assert.Equal(("x\n", string.Empty), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "get", name));
    }

    [Fact]
    public async Task ANameOver255BytesIsRefusedAnd255IsTaken()
    {
        Assert.Equal("error", (await RunAsync(string.Empty, "-d", Root, "digest", new string('n', 256))).Status);
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", "pw", "put", new string('n', 255))).Status);
    }

    [Fact]
    public async Task APathOver1200BytesIsRefused()
    {
        // The root, a slash, the user, a slash and the name, with its NUL, fill 1200 bytes at most.
        string root = $"/tmp/{new string('r', 1200 - 5 - 1 - 6 - 1 - 200 - 1)}";
        string name = new string('n', 200);
        Assert.Equal(($"secstore2: {name}: cannot open file\n", "error"), await RunAsync(string.Empty, "-d", root, "digest", name));
        Assert.Equal(($"secstore2: {name}n: store path too long\n", "error"), await RunAsync(string.Empty, "-d", root, "digest", name + "n"));
    }

    [Fact]
    public async Task AWriteWhoseTemporaryNameIsTooLongIsRefused()
    {
        string root = $"/tmp/{new string('r', 1200 - 5 - 1 - 6 - 1 - 200 - 1)}";
        (string output, string status) = await RunAsync("x\n", "-d", root, "-P", "pw", "put", new string('n', 200));
        Assert.Equal(($"secstore2: {new string('n', 200)}: path too long\n", "error"), (output, status));
    }

    [Fact]
    public async Task AMissingFileIsReportedByEachCommand()
    {
        foreach (string[] args in new[] { new[] { "-P", "pw", "get", "nofile" }, ["-P", "pw", "verify", "nofile"], ["digest", "nofile"] })
        {
            Assert.Equal(("secstore2: nofile: cannot open file\n", "error"), await RunAsync(string.Empty, ["-d", Root, .. args]));
        }
    }

    [Fact]
    public async Task ListingGivesEachFilesEpochRevisionSizesAndDigest()
    {
        await PutAsync("factotum", "key proto=pass !password=x");
        byte[] blob = await h.BytesAsync($"{Dir}/factotum");
        string digest = Convert.ToHexString(blob.AsSpan(blob.Length - Sc2.Diglen, 16)).ToLowerInvariant();
        Assert.Equal(($"factotum  epoch 1  rev 1  ciphertext {blob.Length}  plain 27  digest {digest}\n", string.Empty), await RunAsync(string.Empty, "-d", Root, "list"));
    }

    [Fact]
    public async Task ListingNamesAFileItCannotReadOrParse()
    {
        await RunAsync(string.Empty, "-d", Root, "init");
        await h.WriteFileAsync($"{Dir}/garbage", "not a blob"u8.ToArray());
        await h.MkdirAsync($"{Dir}/adir");
        (string output, string status) = await RunAsync(string.Empty, "-d", Root, "list");
        Assert.Equal(string.Empty, status);
        Assert.Contains("garbage  bad header: file too short\n", output, StringComparison.Ordinal);
        Assert.Contains("adir  ", output, StringComparison.Ordinal);

        await h.Init.WStatAsync($"{Dir}/garbage", Mode(0b010_000_000));
        output = (await RunAsync(string.Empty, "-d", Root, "list")).Out;
        Assert.Contains("garbage  unreadable: cannot open file\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("garbage  bad header", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStoreDirectoryItCannotReadIsReported()
    {
        await RunAsync(string.Empty, "-d", Root, "init");
        await h.Init.WStatAsync(Dir, Mode((uint)NinePConstants.FileMode9P.DMDIR | 0b011_000_000));
        Assert.Equal(("secstore2: cannot open directory\n", "error"), await RunAsync(string.Empty, "-d", Root, "list"));
        Assert.Equal(("secstore2: list: cannot open directory\n", "error"), await RunAsync("x\n", "-d", Root, "-P", "pw", "put", "f"));
        Assert.Equal(("secstore2: list: cannot open directory\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd"));
    }

    [Fact]
    public async Task OnlyBackupsOfValidNamesWithoutTheirFileAreListed()
    {
        await PutAsync("notes", "n");
        await PutAsync("kept", "k");
        await h.WriteFileAsync($"{Dir}/.kept.old", [1]);
        await h.WriteFileAsync($"{Dir}/.a b.old", [1]);
        await h.WriteFileAsync($"{Dir}/.old", [1]);
        await h.WriteFileAsync($"{Dir}/.x.olds", [1]);
        await h.WriteFileAsync($"{Dir}/..old", [1]);
        await h.WriteFileAsync($"{Dir}/x.old", [1]);
        await h.WriteFileAsync($"{Dir}/.a.old", [1]);
        (string output, _) = await RunAsync(string.Empty, "-d", Root, "list");
        string[] names = [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split("  ")[0]).Order(StringComparer.Ordinal)];
        Assert.Equal(["a", "kept", "notes", "x.old"], names);
    }

    [Fact]
    public async Task ABackupIsReadOnlyWhenItsFileIsGone()
    {
        await PutAsync("notes", "new");
        await h.WriteFileAsync($"{Dir}/.notes.old", "stale"u8.ToArray());
        Assert.Equal(("new\n", string.Empty), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "get", "notes"));
        Assert.Equal(("secstore2: gone: cannot open file\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "get", "gone"));
    }

    [Fact]
    public async Task AFileOverTheLargestBlobIsRefused()
    {
        await RunAsync(string.Empty, "-d", Root, "init");
        await h.WriteFileAsync($"{Dir}/big", new byte[Sc2.Maxfile + 1]);
        Assert.Equal(("secstore2: big: file too large\n", "error"), await RunAsync(string.Empty, "-d", Root, "digest", "big"));
        await h.WriteFileAsync($"{Dir}/most", new byte[Sc2.Maxfile]);
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "digest", "most")).Status);
    }

    [Fact]
    public async Task VerifyAndGetRefuseAWrongPassword()
    {
        await PutAsync("notes", "n");
        Assert.Equal(("secstore2: notes: wrong password or corrupt file\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "wrong", "verify", "notes"));
    }

    [Fact]
    public async Task PutRefusesToReplaceAFileThatIsNoSecstore2File()
    {
        await RunAsync(string.Empty, "-d", Root, "init");
        await h.WriteFileAsync($"{Dir}/notes", "plain text"u8.ToArray());
        Assert.Equal(("secstore2: notes: the existing file is not a secstore2 file; remove it first\n", "error"), await RunAsync("x\n", "-d", Root, "-P", "pw", "put", "notes"));
    }

    [Fact]
    public async Task PutPassesOverFilesThatAreNoSecstore2FilesToFindTheStoresPassword()
    {
        await RunAsync(string.Empty, "-d", Root, "init");
        await h.WriteFileAsync($"{Dir}/aaa", "plain text"u8.ToArray());
        await h.Init.WStatAsync($"{Dir}/aaa", Mode(0b010_000_000));
        await h.WriteFileAsync($"{Dir}/bbb", "plain text"u8.ToArray());
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", "first", "put", "notes")).Status);
        Assert.Equal(string.Empty, (await RunAsync("y\n", "-d", Root, "-P", "first", "put", "more")).Status);
        (string output, string status) = await RunAsync("y\n", "-d", Root, "-P", "other", "put", "third");
        Assert.Equal("error", status);
        Assert.Matches("^secstore2: (notes|more): wrong password or corrupt file\nsecstore2: files in a store share one password; change it with passwd\n$", output);
    }

    [Fact]
    public async Task APasswordOf256BytesIsRefusedAnd255Taken()
    {
        Assert.Equal(("secstore2: password too long\n", "error"), await RunAsync("x\n", "-d", Root, "-P", new string('p', 256), "put", "f"));
        Assert.Equal(("secstore2: password too long\n", "error"), await RunAsync("x\n", "-d", Root, "-P", "pw", "-N", new string('p', 256), "passwd"));
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", new string('p', 255), "put", "f")).Status);
        Assert.Equal(("secstore2: password too long\n", "error"), await RunAsync("x\n", "-d", Root, "-P", new string('p', 256), "put", "f"));
        Assert.Equal(("secstore2: password too long\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", new string('p', 256), "get", "f"));
    }

    [Fact]
    public async Task APasswordTypedIsAskedForWithEchoOffAndTakenToItsFirst255Bytes()
    {
        // With echo off, the console shows the prompts and readcons's newline after each, and
        // not what was typed.
        h.Console.Type($"{new string('p', 300)}\n{new string('p', 300)}\n");
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "put", "f")).Status);
        Assert.Equal("password: \nagain: \n", h.Console.Text);
        Assert.Equal(("x\n", string.Empty), await RunAsync(string.Empty, "-d", Root, "-P", new string('p', 255), "get", "f"));

        h.Console.Type("pppp\n");
        Assert.Equal("error", (await RunAsync(string.Empty, "-d", Root, "get", "f")).Status);
        Assert.Equal("password: \nagain: \npassword: \n", h.Console.Text);

        // 256 bytes are cut to 255 as 300 are.
        h.Console.Type($"{new string('q', 256)}\n{new string('q', 256)}\n");
        Assert.Equal(string.Empty, (await RunAsync("y\n", "-d", "/tmp/other", "put", "f")).Status);
        Assert.Equal(("y\n", string.Empty), await RunAsync(string.Empty, "-d", "/tmp/other", "-P", new string('q', 255), "get", "f"));
    }

    [Fact]
    public async Task AnEmptyPasswordTypedIsRefused()
    {
        h.Console.Type("\n");
        Assert.Equal(("secstore2: empty password\n", "error"), await RunAsync("x\n", "-d", Root, "put", "f"));
        h.Console.Type("pw\n\n");
        Assert.Equal(("secstore2: empty password\n", "error"), await RunAsync("x\n", "-d", Root, "put", "f"));
        await PutAsync("f", "x");
        h.Console.Type("\n");
        Assert.Equal(("secstore2: empty password\n", "error"), await RunAsync("x\n", "-d", Root, "put", "f"));
        h.Console.Type("\n");
        Assert.Equal(("secstore2: empty password\n", "error"), await RunAsync(string.Empty, "-d", Root, "verify", "f"));
    }

    [Fact]
    public async Task AnAbortedPasswordIsAnEmptyOne()
    {
        h.Console.Type("p\x7f");
        Assert.Equal(("secstore2: empty password\n", "error"), await RunAsync("x\n", "-d", Root, "put", "f"));
    }

    [Fact]
    public async Task APasswordWithNoConsoleCannotBeAskedFor()
    {
        await h.Init.UnmountAsync(null, "/dev");
        Assert.Equal(("secstore2: cannot open /dev/cons\n", "error"), await RunAsync("x\n", "-d", Root, "-u", "glenda", "put", "f"));
    }

    [Fact]
    public async Task ATypedPasswordOpensWhatItSealed()
    {
        h.Console.Type("pw\npw\n");
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "put", "f")).Status);
        h.Console.Type("pw\n");
        Assert.Equal(string.Empty, (await RunAsync("y\n", "-d", Root, "put", "g")).Status);
        h.Console.Type("pw\n");
        Assert.Equal(("ok 2 bytes\n", string.Empty), await RunAsync(string.Empty, "-d", Root, "verify", "g"));
        Assert.Equal("password: \nagain: \npassword: \npassword: \n", h.Console.Text);
    }

    [Fact]
    public async Task PasswdAsksForTheNewPasswordTwice()
    {
        await PutAsync("f", "x");
        h.Console.Type("new\nnot new\n");
        Assert.Equal(("secstore2: passwords do not match\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "passwd"));
        h.Console.Type("new\n\n");
        Assert.Equal(("secstore2: empty password\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "passwd"));
        h.Console.Type("new\nnew\n");
        Assert.Equal(("re-encrypted f epoch 2\n", string.Empty), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "passwd"));
        Assert.EndsWith("new password: \nagain: \n", h.Console.Text, StringComparison.Ordinal);
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "-P", "new", "verify", "f")).Status);
    }

    [Fact]
    public async Task PasswdSealsEachFileUnderANewSaltAndNonceAtTheNextRevision()
    {
        await PutAsync("a", "x");
        await PutAsync("a", "x");
        await PutAsync("b", "y");
        Assert.Null(Sc2.Parse(await h.BytesAsync($"{Dir}/a"), out Sc2head a));
        Assert.Null(Sc2.Parse(await h.BytesAsync($"{Dir}/b"), out Sc2head b));
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd")).Status);
        Assert.Null(Sc2.Parse(await h.BytesAsync($"{Dir}/a"), out Sc2head a2));
        Assert.Null(Sc2.Parse(await h.BytesAsync($"{Dir}/b"), out Sc2head b2));
        Assert.Equal((2u, 3u), (a2.Epoch, a2.Rev));
        Assert.Equal((2u, 2u), (b2.Epoch, b2.Rev));
        Assert.Equal(a2.Salt, b2.Salt);
        Assert.NotEqual(a.Salt, a2.Salt);
        Assert.NotEqual(new byte[Sc2.Saltlen], a2.Salt);
        Assert.NotEqual(a.Nonce, a2.Nonce);
        Assert.NotEqual(b.Nonce, b2.Nonce);
        Assert.NotEqual(a2.Nonce, b2.Nonce);
    }

    [Fact]
    public async Task APasswordIsDerivedOnceForAStoreUnderOneSalt()
    {
        await PutAsync("a", "x");
        await PutAsync("b", "y");
        await PutAsync("c", "z");
        int derived = 0;
        Sc2.Kdf.Value = (head, pass, master) =>
        {
            Interlocked.Increment(ref derived);
            Secstore2Steps.Fast(head, pass, master);
        };
        Assert.Equal(string.Empty, (await h.RunAsync("w\n", "auth/secstore2", "-d", Root, "-P", "pw", "put", "d")).Status);
        Assert.Equal(1, derived);
        Assert.Equal(string.Empty, (await h.RunAsync(string.Empty, "auth/secstore2", "-d", Root, "-P", "pw", "-N", "new", "passwd")).Status);
        Assert.Equal(3, derived);
    }

    [Fact]
    public async Task PasswdWithNoFilesSaysSo()
    {
        Assert.Equal(("no files to re-encrypt\n", string.Empty), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd"));
    }

    [Fact]
    public async Task PasswdRefusesAStoreWithAFileItCannotOpen()
    {
        await PutAsync("f", "x");
        await h.WriteFileAsync($"{Dir}/g", "plain"u8.ToArray());
        Assert.Equal(("secstore2: g: file too short\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd"));
        await h.Init.WStatAsync($"{Dir}/g", Mode(0b010_000_000));
        Assert.Equal(("secstore2: g: cannot open file\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd"));
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "-P", "pw", "verify", "f")).Status);
    }

    [Fact]
    public async Task PasswdRefusesMoreThan512Files()
    {
        await RunAsync(string.Empty, "-d", Root, "init");
        for (int i = 0; i < 513; i++)
        {
            await h.WriteFileAsync($"{Dir}/f{i}", []);
        }

        Assert.Equal(("secstore2: list: too many files\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd"));
        await h.Init.RemoveAsync($"{Dir}/f512");
        Assert.Equal(("secstore2: f0: file too short\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd"));
    }

    [Fact]
    public async Task PasswdNamesTheFilesInstalledBeforeOneThatCouldNotBe()
    {
        await PutAsync("a", "x");
        await PutAsync("b", "y");
        string[] order = [.. (await RunAsync(string.Empty, "-d", Root, "list")).Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split("  ")[0])];

        // The first install failing installs nothing, and names nothing installed.
        await BlockAsync(order[0]);
        Assert.Equal(($"secstore2: {order[0]}: cannot move the old file aside\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd"));
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "-P", "pw", "verify", order[1])).Status);
        await UnblockAsync(order[0]);

        await BlockAsync(order[1]);
        (string output, string status) = await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd");
        Assert.Equal("error", status);
        Assert.Equal($"re-encrypted {order[0]} epoch 2\nsecstore2: {order[1]}: cannot move the old file aside\nsecstore2: the files listed above as re-encrypted use the new password; the rest still use the old one\n", output);
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "-P", "new", "verify", order[0])).Status);
        Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-d", Root, "-P", "pw", "verify", order[1])).Status);
    }

    [Fact]
    public async Task AFileThatCannotBeMovedAsideIsLeftAsItWas()
    {
        await PutAsync("notes", "old");
        byte[] before = await h.BytesAsync($"{Dir}/notes");
        await BlockAsync("notes");
        Assert.Equal(("secstore2: notes: cannot move the old file aside\n", "error"), await RunAsync("new\n", "-d", Root, "-P", "pw", "put", "notes"));
        Assert.Equal(before, await h.BytesAsync($"{Dir}/notes"));
        Assert.DoesNotContain(".notes.tmp.", (await RunAsync(string.Empty, "-d", Root, "list")).Out + await ListingAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStoreDirectoryThatCannotBeWrittenIsReported()
    {
        await PutAsync("notes", "old");
        await h.Init.WStatAsync(Dir, Mode((uint)NinePConstants.FileMode9P.DMDIR | 0b101_000_000));
        Assert.Equal(("secstore2: notes: cannot create temporary file\n", "error"), await RunAsync("new\n", "-d", Root, "-P", "pw", "put", "notes"));
    }

    [Fact]
    public async Task ALeftoverTemporaryFileOfTheSameProcessIsReplaced()
    {
        await RunAsync(string.Empty, "-d", Root, "init");

        // The next process is the next pid, or one soon after it.
        long next = h.Kernel.Processes.Keys.Max() + 1;
        for (long pid = next; pid < next + 16; pid++)
        {
            await h.WriteFileAsync($"{Dir}/.notes.tmp.{pid}", [9]);
        }

        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", "pw", "put", "notes")).Status);
        Assert.Equal(("x\n", string.Empty), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "get", "notes"));
    }

    [Fact]
    public async Task AHiddenFileOfTheNameIsNotTheTemporaryFile()
    {
        await RunAsync(string.Empty, "-d", Root, "init");
        await h.WriteFileAsync($"{Dir}/.notes", [7]);
        await PutAsync("notes", "x");
        Assert.Equal([7], await h.BytesAsync($"{Dir}/.notes"));
    }

    [Fact]
    public async Task TheStoreLeavesNoDescriptorOpen()
    {
        var s = new Sc2store(h.Init, Root, "glenda");
        Assert.Null(await s.OpenAsync());
        string fds = await FdsAsync();
        Assert.Null(await s.WriteAsync("notes", [1, 2, 3]));
        Assert.Null(await s.WriteAsync("notes", [4, 5]));
        Assert.Equal([4, 5], (await s.ReadAsync("notes")).Blob);
        Assert.Equal(["notes"], (await s.ListAsync()).Names);
        Assert.Equal(fds, await FdsAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWriteRefusedOrTakingNothingFailsAndLeavesNoTemporaryFile(bool refused)
    {
        await using FileServerHarness server = await MountedAsync();
        if (refused)
        {
            server.WriteRefusal = "disk full";
        }
        else
        {
            server.WriteLimit = 0;
        }

        Assert.Equal(("secstore2: notes: write failed\n", "error"), await RunAsync("x\n", "-d", Root, "-P", "pw", "put", "notes").WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Empty(await server.Root.ReaddirAsync(CancellationToken.None));
    }

    [Fact]
    public async Task AStoreWhoseDirectoryOrFileCannotBeReadFails()
    {
        await using FileServerHarness server = await MountedAsync(new NinePFile("notes", [1]));
        server.FileReadRefusal = ("notes", "disk on fire");
        Assert.Equal(("secstore2: notes: read failed\n", "error"), await RunAsync(string.Empty, "-d", Root, "digest", "notes"));
        server.ReadRefusal = "disk on fire";
        Assert.Equal(("secstore2: directory read failed\n", "error"), await RunAsync(string.Empty, "-d", Root, "list"));
    }

    [Fact]
    public async Task AFileThatCannotBeInstalledIsPutBackAndItsTemporaryFileRemoved()
    {
        await PutAsync("notes", "old");
        await using FileServerHarness server = await MountedAsync(new NinePFile("notes", await h.BytesAsync($"{Dir}/notes")));
        server.WStatRefusal = (".notes.tmp.", "permission denied");
        Assert.Equal(("secstore2: notes: cannot install file\n", "error"), await RunAsync("new\n", "-d", Root, "-P", "pw", "put", "notes"));

        // The old file was moved aside, the new one refused its name, and the old one was renamed
        // back: the third wstat. NinePSharp's in-memory tree cannot rename a file twice, so there
        // it keeps the name .notes.old.
        Assert.Equal(3, server.WStats);
        Assert.Equal([".notes.old"], (await server.Root.ReaddirAsync(CancellationToken.None)).Select(n => n.Name));
    }

    [Fact]
    public async Task APlaintextOver8MiBIsRefused()
    {
        Assert.Equal(("secstore2: f: plaintext too large\n", "error"), await RunAsync(new string('x', Sc2.Maxpt + 1), "-d", Root, "-P", "pw", "put", "f"));
        Assert.False(await h.ExistsAsync($"{Dir}/f"));
    }

    [Fact]
    public async Task ABadKdfInTheReferenceFileIsReported()
    {
        await RunAsync(string.Empty, "-d", Root, "init");
        Sc2head head = Sc2.Init("glenda", "notes");
        head.M = 1024;
        Assert.Null(Sc2.SealKey(head, new byte[Sc2.Keylen], "x"u8, out byte[] blob));
        await h.WriteFileAsync($"{Dir}/notes", blob);
        Assert.Equal("secstore2: notes: KDF below the minimum work factor\nsecstore2: files in a store share one password; change it with passwd\n", (await RunAsync("y\n", "-d", Root, "-P", "pw", "put", "notes")).Out);
        Assert.Equal(("secstore2: notes: KDF below the minimum work factor\n", "error"), await RunAsync(string.Empty, "-d", Root, "-P", "pw", "-N", "new", "passwd"));
    }

    [Theory]
    [InlineData("5x", 5u)]
    [InlineData("abc", 1u)]
    [InlineData("0", 1u)]
    [InlineData("-3", 1u)]
    public async Task TheEpochIsStrtolsNumberAndOnlyAPositiveOneIsTaken(string epoch, uint want)
    {
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", "pw", "-e", epoch, "put", "f")).Status);
        Assert.Null(Sc2.Parse(await h.BytesAsync($"{Dir}/f"), out Sc2head head));
        Assert.Equal(want, head.Epoch);
    }

    [Fact]
    public async Task AnEpochEqualToTheFilesIsTaken()
    {
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", "pw", "-e", "5", "put", "f")).Status);
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", "pw", "-e", "5", "put", "f")).Status);
        Assert.Equal(string.Empty, (await RunAsync("x\n", "-d", Root, "-P", "pw", "-e", "2", "put", "g")).Status);
        Assert.Null(Sc2.Parse(await h.BytesAsync($"{Dir}/g"), out Sc2head head));
        Assert.Equal(2u, head.Epoch);
    }

    [Fact]
    public async Task PutAndPasswdUseTheRealKdfWhenNoTestReplacesIt()
    {
        Assert.Equal(string.Empty, (await h.RunAsync("x\n", "auth/secstore2", "-d", Root, "-P", "pw", "put", "f")).Status);
        Sc2.Kdf.Value = null;
        byte[] blob = await h.BytesAsync($"{Dir}/f");
        Assert.Null(Sc2.Parse(blob, out Sc2head head));
        byte[] master = new byte[32];
        Argon2.Argon2id(master, "pw"u8, head.Salt, head.M, head.T, head.P);
        Assert.Null(Sc2.OpenKey(blob, head, Blake2b.Hash(32, [.. "secstore2 file"u8, .. master]), out byte[] pt));
        Assert.Equal("x\n"u8.ToArray(), pt);
    }

    private static Stat Mode(uint mode)
    {
        Stat d = Process.NullDir;
        return new Stat(0, d.Type, d.Dev, d.Qid, mode, d.Atime, d.Mtime, d.Length, d.Name, d.Uid, d.Gid, d.Muid);
    }

    // NinePSharp's file server holding the files given, mounted on the store's directory, to fail
    // what Fog's own files do not.
    private async Task<FileServerHarness> MountedAsync(params INinePNode[] files)
    {
        await RunAsync(string.Empty, "-d", Root, "init");
        var server = new FileServerHarness();
        foreach (INinePNode f in files)
        {
            server.Root.AddChild(f);
        }

        (int client, int served) = await h.Init.PipeAsync();
        server.Serve(h.Init, served);
        await h.Init.MountAsync(client, -1, Dir, MountFlags.Replace | MountFlags.Create, string.Empty);
        return server;
    }

    // init's descriptors and their names.
    private async Task<string> FdsAsync()
    {
        int f = await h.Init.OpenAsync($"/proc/{h.Init.Pid}/fd", NinePConstants.OREAD);
        var text = new StringBuilder();
        for (ReadOnlyMemory<byte> b; !(b = await h.Init.ReadAsync(f, 8192)).IsEmpty;)
        {
            text.Append(Encoding.UTF8.GetString(b.Span));
        }

        await h.Init.CloseAsync(f);
        return string.Join('\n', text.ToString().Split('\n').Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(w => w.Length > 1).Select(w => $"{w[0]} {w[^1]}"));
    }

    // A directory with a file in it where the file's .name.old goes, which neither a remove nor
    // a rename onto it can take.
    private async Task BlockAsync(string name)
    {
        await h.MkdirAsync($"{Dir}/.{name}.old");
        await h.WriteFileAsync($"{Dir}/.{name}.old/x", []);
    }

    private async Task UnblockAsync(string name)
    {
        await h.Init.RemoveAsync($"{Dir}/.{name}.old/x");
        await h.Init.RemoveAsync($"{Dir}/.{name}.old");
    }

    private async Task<string> ListingAsync()
    {
        int fd = await h.Init.OpenAsync(Dir, NinePConstants.OREAD);
        var names = new List<string>();
        for (IReadOnlyList<Stat> d; (d = await h.Init.DirReadAsync(fd)).Count > 0;)
        {
            names.AddRange(d.Select(s => s.Name));
        }

        await h.Init.CloseAsync(fd);
        return string.Join(' ', names);
    }

    private async Task PutAsync(string name, string text) => Assert.Equal(string.Empty, (await RunAsync($"{text}\n", "-d", Root, "-P", "pw", "put", name)).Status);

    private Task<(string Out, string Status)> RunAsync(string stdin, params string[] args)
    {
        Sc2.Kdf.Value = Secstore2Steps.Fast;
        return h.RunAsync(stdin, ["auth/secstore2", .. args]);
    }
}
