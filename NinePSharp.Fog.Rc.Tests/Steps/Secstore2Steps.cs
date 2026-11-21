using System.Text;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Rc.Tests.Support;
using NinePSharp.Messages;
using Reqnroll;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests.Steps;

// auth/secstore2 run in Fog's processes as secstore's tests run secstore. Argon2id over 256 MiB
// would take seconds a run, so the runs here derive the master key by BLAKE2b of the password,
// salt and parameters; Sc2Tests holds the real derivation to the C build's vector.
[Binding]
[Scope(Feature = "auth/secstore2 keeps a user's files under one password, sealed with Monocypher's primitives")]
public sealed class Secstore2Steps : IAsyncDisposable
{
    private readonly Dictionary<string, byte[]> before = [];
    private SecstoreHarness h = null!;
    private string root = string.Empty;
    private (string Out, string Status) last;

    // A master key from the password, salt and parameters, quickly.
    public static void Fast(Sc2head head, ReadOnlyMemory<byte> pass, Memory<byte> master)
    {
        byte[] p = new byte[12];
        BitConverter.GetBytes(head.T).CopyTo(p, 0);
        BitConverter.GetBytes(head.M).CopyTo(p, 4);
        BitConverter.GetBytes(head.P).CopyTo(p, 8);
        Blake2b.Hash(32, [.. pass.Span, .. head.Salt, .. p]).CopyTo(master);
    }

    public async ValueTask DisposeAsync()
    {
        if (h is not null)
        {
            await h.DisposeAsync();
        }
    }

    [Given("a Fog machine where glenda's secstore2 root is {string}")]
    public async Task GivenAMachine(string dir)
    {
        h = await SecstoreHarness.StartAsync();
        root = dir;
    }

    [Given("glenda's store holds {string} under {string}")]
    public async Task GivenHolds(string name, string pass) => Ok(await PutAsync(name, name, pass));

    [Given("glenda's store holds {string} under {string} at epoch {int}")]
    public async Task GivenHoldsAt(string name, string pass, int epoch) => Ok(await PutAsync(name, name, pass, epoch));

    [Given("glenda's store holds {string} and {string} under {string}")]
    public async Task GivenHoldsTwo(string a, string b, string pass)
    {
        Ok(await PutAsync(a, a, pass));
        Ok(await PutAsync(b, b, pass));
        before[a] = await h.BytesAsync(File(a));
        before[b] = await h.BytesAsync(File(b));
    }

    [Given("the store's directory holds {string}")]
    public Task GivenDirectoryHolds(string name) => h.WriteFileAsync(File(name), [1, 2, 3]);

    [Given("{string} has been renamed {string}, as a write cut short leaves it")]
    public async Task GivenRenamed(string name, string to)
    {
        Stat d = Process.NullDir;
        await h.Init.WStatAsync(File(name), new Stat(0, d.Type, d.Dev, d.Qid, d.Mode, d.Atime, d.Mtime, d.Length, to, d.Uid, d.Gid, d.Muid));
    }

    [When("glenda puts {string} as {string} with the password {string}")]
    public async Task WhenPuts(string text, string name, string pass)
    {
        if (await h.ExistsAsync(File(name)))
        {
            before[name] = await h.BytesAsync(File(name));
        }

        last = await PutAsync(text, name, pass);
    }

    [When("glenda puts {string} as {string} with the password {string} at epoch {int}")]
    public async Task WhenPutsAt(string text, string name, string pass, int epoch) => last = await PutAsync(text, name, pass, epoch);

    [When("glenda puts {string} as {string}, typing {string} and then {string} on the console")]
    public async Task WhenPutsTyping(string text, string name, string first, string second)
    {
        h.Console.Type($"{first}\n{second}\n");
        last = await RunAsync($"{text}\n", "put", name);
    }

    [When("glenda gets {string} with {string}")]
    public async Task WhenGets(string name, string pass) => last = await RunAsync(string.Empty, "-P", pass, "get", name);

    [When("glenda asks for the digest of {string} with nothing on the console")]
    public async Task WhenDigest(string name) => last = await RunAsync(string.Empty, "digest", name);

    [When("glenda changes the password from {string} to {string}")]
    public async Task WhenPasswd(string from, string to) => last = await RunAsync(string.Empty, "-P", from, "-N", to, "passwd");

    [When("glenda lists the store")]
    public async Task WhenLists() => last = await RunAsync(string.Empty, "list");

    [Then("getting {string} with {string} prints {string}")]
    public async Task ThenGettingPrints(string name, string pass, string text)
    {
        Assert.Equal(($"{text}\n", string.Empty), await RunAsync(string.Empty, "-P", pass, "get", name));
    }

    [Then("verifying {string} with {string} prints {string}")]
    public async Task ThenVerifyingPrints(string name, string pass, string line)
    {
        Assert.Equal(($"{line}\n", string.Empty), await RunAsync(string.Empty, "-P", pass, "verify", name));
    }

    [Then("the store's directories are mode 0700 and {string} is mode 0600")]
    public async Task ThenModes(string name)
    {
        Assert.Equal(0b111_000_000u, (await h.Init.StatAsync(root)).Mode & 0b111_111_111);
        Assert.Equal(0b111_000_000u, (await h.Init.StatAsync($"{root}/glenda")).Mode & 0b111_111_111);
        Assert.Equal(0b110_000_000u, (await h.Init.StatAsync(File(name))).Mode & 0b111_111_111);
    }

    [Then("secstore2 fails with {string}")]
    public void ThenFailsWith(string message)
    {
        Assert.Equal("error", last.Status);
        Assert.Contains($"{message}\n", last.Out, StringComparison.Ordinal);
    }

    [Then("secstore2 fails")]
    public void ThenFails() => Assert.Equal("error", last.Status);

    [Then("it prints the BLAKE2b-256 of the file in hex")]
    public async Task ThenPrintsDigest()
    {
        Assert.Equal(string.Empty, last.Status);
        byte[] blob = await h.BytesAsync(File("factotum"));
        Assert.Equal($"{Convert.ToHexString(Blake2b.Hash(32, blob)).ToLowerInvariant()}\n", last.Out);
    }

    [Then("{string} is unchanged")]
    public async Task ThenUnchanged(string name) => Assert.Equal(before[name], await h.BytesAsync(File(name)));

    [Then("{string} and {string} are unchanged")]
    public async Task ThenBothUnchanged(string a, string b)
    {
        await ThenUnchanged(a);
        await ThenUnchanged(b);
    }

    [Then("the store has no {string}")]
    public async Task ThenNo(string name) => Assert.False(await h.ExistsAsync(File(name)));

    [Then("the store has {string} and no {string}")]
    public async Task ThenHasAndNo(string name, string gone)
    {
        Assert.True(await h.ExistsAsync(File(name)));
        Assert.False(await h.ExistsAsync(File(gone)));
    }

    [Then("{string} and {string} have the same salt")]
    public async Task ThenSameSalt(string a, string b) => Assert.Equal(await SaltAsync(a), await SaltAsync(b));

    [Then("{string} and {string} have the same salt, not the one before")]
    public async Task ThenSameNewSalt(string a, string b)
    {
        await ThenSameSalt(a, b);
        Assert.NotEqual(before[a].AsSpan(24, Sc2.Saltlen).ToArray(), await SaltAsync(a));
    }

    [Then("listing shows {string}")]
    public async Task ThenListingShows(string line)
    {
        (string output, string status) = await RunAsync(string.Empty, "list");
        Assert.Equal(string.Empty, status);
        Assert.Contains($"{line}  ciphertext ", output, StringComparison.Ordinal);
    }

    [Then("it prints {string} and {string}")]
    public void ThenPrintsBoth(string a, string b)
    {
        Assert.Equal(string.Empty, last.Status);
        Assert.Contains($"{a}\n", last.Out, StringComparison.Ordinal);
        Assert.Contains($"{b}\n", last.Out, StringComparison.Ordinal);
    }

    [Then("{string} and {string} open with {string} and not with {string}")]
    public async Task ThenOpen(string a, string b, string with, string without)
    {
        foreach (string name in new[] { a, b })
        {
            Assert.Equal(string.Empty, (await RunAsync(string.Empty, "-P", with, "verify", name)).Status);
            Assert.Equal("error", (await RunAsync(string.Empty, "-P", without, "verify", name)).Status);
        }
    }

    [Then("the listing names only {string}")]
    public void ThenListingNamesOnly(string name)
    {
        Assert.Equal(string.Empty, last.Status);
        string[] lines = last.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal([name], lines.Select(l => l.Split("  ")[0]));
    }

    private static void Ok((string Out, string Status) run) => Assert.Equal(string.Empty, run.Status);

    private string File(string name) => $"{root}/glenda/{name}";

    private async Task<byte[]> SaltAsync(string name) => (await h.BytesAsync(File(name))).AsSpan(24, Sc2.Saltlen).ToArray();

    private Task<(string Out, string Status)> PutAsync(string text, string name, string pass, int epoch = 0)
        => epoch > 0 ? RunAsync($"{text}\n", "-P", pass, "-e", $"{epoch}", "put", name) : RunAsync($"{text}\n", "-P", pass, "put", name);

    private Task<(string Out, string Status)> RunAsync(string stdin, params string[] args)
    {
        Sc2.Kdf.Value = Fast;
        return h.RunAsync(stdin, ["auth/secstore2", "-d", root, .. args]);
    }
}
