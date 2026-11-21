using System.Security.Cryptography;
using System.Text;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Commands;

// auth/secstore2, as hellatablet's secstore2.c: lists, gets, puts, verifies and digests the
// files of a user's secstore2 store, and seals them all again under a new password. Every file
// in a store is under one password: put checks it against a file already there and seals under
// that file's salt and epoch, and passwd seals every file before installing any.
public sealed class Secstore2(Process process)
{
    private const int Passmax = 256;
    private const int Maxfiles = 512;

    public static Task MainAsync(Process process, IReadOnlyList<string> argv) => new Secstore2(process).RunAsync(argv);

    private static string? Cachedkey(Keycache kc, Sc2head h, byte[] pass, out byte[] key)
    {
        key = kc.Key;
        if (kc.Kdf is not null && Sc2.SameKdf(kc.Kdf, h))
        {
            return null;
        }

        kc.Kdf = null;
        string? why = Sc2.Derive(h, pass, kc.Key);
        if (why is null)
        {
            kc.Kdf = h.Clone();
        }

        return why;
    }

    private static string? Openblob(byte[] blob, byte[] pass, Keycache kc, out byte[] pt, out Sc2head h)
    {
        pt = [];
        return Sc2.Parse(blob, out h) ?? Cachedkey(kc, h, pass, out byte[] key) ?? Sc2.OpenKey(blob, h, key, out pt);
    }

    private static string Lower(ReadOnlySpan<byte> b) => Convert.ToHexString(b).ToLowerInvariant();

    private async Task RunAsync(IReadOnlyList<string> argv)
    {
        string? root = null, user = null, passopt = null, newopt = null;
        int epoch = 0;
        int i;
        for (i = 1; i < argv.Count; i++)
        {
            string a = argv[i];
            if (a.Length < 2 || a[0] != '-')
            {
                break;
            }

            bool more = i + 1 < argv.Count;
            if (a == "-d" && more)
            {
                root = argv[++i];
            }
            else if (a == "-u" && more)
            {
                user = argv[++i];
            }
            else if (a == "-P" && more)
            {
                passopt = argv[++i];
            }
            else if (a == "-N" && more)
            {
                newopt = argv[++i];
            }
            else if (a == "-e" && more)
            {
                epoch = Libc.Strtol(argv[++i], 10, out _);
            }
            else
            {
                await UsageAsync();
                return;
            }
        }

        if (i >= argv.Count)
        {
            await UsageAsync();
            return;
        }

        string cmd = argv[i++];
        string? name = i < argv.Count ? argv[i] : null;
        root ??= $"{await Cs.GetenvAsync(process, "home") ?? "/tmp"}/lib/secstore2";
        if (user is null)
        {
            user = await Cs.GetenvAsync(process, "SC2_USER");
            if (string.IsNullOrEmpty(user))
            {
                user = await Newns.GetuserAsync(process);
            }
        }

        var s = new Sc2store(process, root, user);
        if (await s.OpenAsync() is { } why)
        {
            await FailAsync(null, why);
            Done(1);
            return;
        }

        int rc;
        if (cmd == "init")
        {
            rc = 0;
        }
        else if (cmd == "list")
        {
            rc = await ListAsync(s);
        }
        else if (string.IsNullOrEmpty(name) && cmd != "passwd")
        {
            await UsageAsync();
            return;
        }
        else if (cmd == "put")
        {
            rc = await PutAsync(s, name!, passopt, epoch);
        }
        else if (cmd == "digest")
        {
            rc = await DigestAsync(s, name!);
        }
        else if (cmd == "get" || cmd == "verify" || cmd == "passwd")
        {
            rc = await WithPasswordAsync(s, cmd, name, passopt, newopt);
        }
        else
        {
            await UsageAsync();
            return;
        }

        Done(rc);
    }

    private async Task<int> WithPasswordAsync(Sc2store s, string cmd, string? name, string? passopt, string? newopt)
    {
        (byte[]? pass, string? why) = await GetpassAsync(passopt, "password");
        if (pass is null)
        {
            await FailAsync(null, why!);
            return 1;
        }

        try
        {
            if (cmd == "get")
            {
                return await GetAsync(s, name!, pass);
            }

            if (cmd == "verify")
            {
                return await VerifyAsync(s, name!, pass);
            }

            (byte[]? newpass, why) = await GetnewpassAsync(newopt, "new password");
            if (newpass is null)
            {
                await FailAsync(null, why!);
                return 1;
            }

            try
            {
                return await PasswdAsync(s, pass, newpass);
            }

            // Stryker disable all : the new password is wiped so no copy of it outlives its use, which no output shows
            finally
            {
                CryptographicOperations.ZeroMemory(newpass);
            }

            // Stryker restore all
        }

        // Stryker disable all : the password is wiped so no copy of it outlives its use, which no output shows
        finally
        {
            CryptographicOperations.ZeroMemory(pass);
        }

        // Stryker restore all
    }

    // A password from -P or -N, or else asked for on the console with echo off. A .NET string
    // cannot be wiped, so only the bytes taken from it are.
    private async Task<(byte[]? Pass, string? Why)> GetpassAsync(string? opt, string prompt)
    {
        if (opt is not null)
        {
            byte[] b = Encoding.UTF8.GetBytes(opt);
            if (b.Length >= Passmax)
            {
                // Stryker disable once Statement : the refused password is wiped so no copy of it outlives the refusal, which no output shows
                CryptographicOperations.ZeroMemory(b);
                return (null, "password too long");
            }

            return (b, null);
        }

        // readcons answers nothing both when the console cannot be opened and when its input ends
        // or is aborted, which sc2os.c's readpass takes as nothing typed.
        string? typed = await Authsrv.ReadconsAsync(process, prompt, null, true);
        if (typed is null && Errstr.Get(process) != "input aborted")
        {
            return (null, "cannot open /dev/cons");
        }

        if (string.IsNullOrEmpty(typed))
        {
            return (null, "empty password");
        }

        byte[] t = Encoding.UTF8.GetBytes(typed);
        return (t.Length < Passmax ? t : t[..(Passmax - 1)], null);
    }

    // A new password, asked for twice unless it came from the command line.
    private async Task<(byte[]? Pass, string? Why)> GetnewpassAsync(string? opt, string prompt)
    {
        (byte[]? pass, string? why) = await GetpassAsync(opt, prompt);
        if (pass is null || opt is not null)
        {
            return (pass, why);
        }

        (byte[]? again, why) = await GetpassAsync(null, "again");
        bool same = again is not null && pass.AsSpan().SequenceEqual(again);

        // Stryker disable all : the second typing is wiped so no copy of it outlives the comparison, which no output shows
        if (again is not null)
        {
            CryptographicOperations.ZeroMemory(again);
        }

        // Stryker restore all
        if (!same)
        {
            // Stryker disable once Statement : the refused password is wiped so no copy of it outlives the refusal, which no output shows
            CryptographicOperations.ZeroMemory(pass);
            return (null, why ?? "passwords do not match");
        }

        return (pass, null);
    }

    private async Task<int> ListAsync(Sc2store s)
    {
        (List<string>? names, string? why) = await s.ListAsync();
        if (names is null)
        {
            await FailAsync(null, why!);
            return 1;
        }

        foreach (string name in names)
        {
            (byte[]? blob, why) = await s.ReadAsync(name);
            if (blob is null)
            {
                await OutAsync($"{name}  unreadable: {why}\n");
                continue;
            }

            why = Sc2.Parse(blob, out Sc2head h);
            if (why is not null)
            {
                await OutAsync($"{name}  bad header: {why}\n");
                continue;
            }

            await OutAsync($"{name}  epoch {h.Epoch}  rev {h.Rev}  ciphertext {blob.Length}  plain {h.Ptxlen}  digest {Lower(blob.AsSpan(blob.Length - Sc2.Diglen, 16))}\n");
        }

        return 0;
    }

    private async Task<int> GetAsync(Sc2store s, string name, byte[] pass)
    {
        (byte[]? pt, int rc) = await OpenAsync(s, name, pass);
        if (pt is not null)
        {
            await WriteAsync(1, pt);

            // Stryker disable once Statement : the plaintext is wiped so no copy of it outlives its writing, which no output shows
            CryptographicOperations.ZeroMemory(pt);
        }

        return rc;
    }

    private async Task<int> VerifyAsync(Sc2store s, string name, byte[] pass)
    {
        (byte[]? pt, int rc) = await OpenAsync(s, name, pass);
        if (pt is not null)
        {
            await OutAsync($"ok {pt.Length} bytes\n");

            // Stryker disable once Statement : the plaintext is wiped so no copy of it outlives the check, which no output shows
            CryptographicOperations.ZeroMemory(pt);
        }

        return rc;
    }

    private async Task<(byte[]? Pt, int Rc)> OpenAsync(Sc2store s, string name, byte[] pass)
    {
        (byte[]? blob, string? why) = await s.ReadAsync(name);
        if (blob is null)
        {
            await FailAsync(name, why!);
            return (null, 1);
        }

        why = Sc2.Open(blob, pass, out byte[] pt, out _);
        if (why is not null)
        {
            await FailAsync(name, why);
            return (null, 1);
        }

        return (pt, 0);
    }

    // The digest of the whole blob, its stored digest too; no password is needed.
    private async Task<int> DigestAsync(Sc2store s, string name)
    {
        (byte[]? blob, string? why) = await s.ReadAsync(name);
        if (blob is null)
        {
            await FailAsync(name, why!);
            return 1;
        }

        await OutAsync($"{Lower(Sc2.Digest(blob))}\n");
        return 0;
    }

    // Checks the password against the file put replaces, or another file in the store, and
    // seals under that file's salt, KDF parameters and epoch; only the first file of an empty
    // store gets a new salt, and asks for its password twice.
    private async Task<int> PutAsync(Sc2store s, string name, string? passopt, int epoch)
    {
        byte[] input = await ReadallAsync();
        var kc = new Keycache();
        byte[]? pass = null;
        try
        {
            (byte[]? reference, string? refname, string? why) = await ReferenceAsync(s, name);
            if (why is not null)
            {
                await FailAsync(refname, why);
                return 1;
            }

            Sc2head h = Sc2.Init(s.User, name);
            Sc2head rh = new();
            if (reference is not null)
            {
                (pass, why) = await GetpassAsync(passopt, "password");
                if (pass is null)
                {
                    await FailAsync(null, why!);
                    return 1;
                }

                why = Openblob(reference, pass, kc, out byte[] refpt, out rh);
                if (why is not null)
                {
                    await FailAsync(refname, why);
                    await FailAsync(null, "files in a store share one password; change it with passwd");
                    return 1;
                }

                // Stryker disable once Statement : the reference file's plaintext is wiped so no copy of it outlives the check, which no output shows
                CryptographicOperations.ZeroMemory(refpt);
                (h.T, h.M, h.P, h.Epoch) = (rh.T, rh.M, rh.P, rh.Epoch);
                rh.Salt.CopyTo(h.Salt, 0);
                if (refname == name)
                {
                    h.Rev = rh.Rev + 1;
                }
            }
            else
            {
                (pass, why) = await GetnewpassAsync(passopt, "password");
                if (pass is null)
                {
                    await FailAsync(null, why!);
                    return 1;
                }

                Authsrv.Genrandom(h.Salt);
            }

            if (epoch > 0)
            {
                if (refname == name && (uint)epoch < rh.Epoch)
                {
                    await FailAsync(name, "epoch is lower than the existing file's");
                    return 1;
                }

                h.Epoch = (uint)epoch;
            }

            Authsrv.Genrandom(h.Nonce);
            byte[] blob = [];
            why = Cachedkey(kc, h, pass, out byte[] key) ?? Sc2.SealKey(h, key, input, out blob);
            if (why is not null)
            {
                await FailAsync(name, why);
                return 1;
            }

            why = await s.WriteAsync(name, blob);
            if (why is not null)
            {
                await FailAsync(name, why);
                return 1;
            }

            return 0;
        }

        // Stryker disable all : the plaintext, key and password are wiped so no copy of them outlives the put, which no output shows
        finally
        {
            CryptographicOperations.ZeroMemory(input);
            kc.Drop();
            if (pass is not null)
            {
                CryptographicOperations.ZeroMemory(pass);
            }
        }

        // Stryker restore all
    }

    // The file put replaces, or the first other file in the store that parses; neither in an
    // empty store. A file being replaced that is no secstore2 file is refused.
    private async Task<(byte[]? Blob, string? Name, string? Why)> ReferenceAsync(Sc2store s, string name)
    {
        (byte[]? blob, _) = await s.ReadAsync(name);
        if (blob is not null)
        {
            return Sc2.Parse(blob, out _) is null ? (blob, name, null) : (null, name, "the existing file is not a secstore2 file; remove it first");
        }

        (List<string>? names, string? why) = await s.ListAsync();
        if (names is null)
        {
            return (null, "list", why);
        }

        foreach (string other in names)
        {
            if ((await s.ReadAsync(other)).Blob is { } b && Sc2.Parse(b, out _) is null)
            {
                return (b, other, null);
            }
        }

        return (null, null, null);
    }

    // Opens every file, then seals every file under one new salt with its epoch and revision one
    // higher, and only then installs them, so a wrong password or a failure to seal changes
    // nothing. Only the installs can stop part way, and the files already installed are named.
    private async Task<int> PasswdAsync(Sc2store s, byte[] oldpass, byte[] newpass)
    {
        (List<string>? names, string? why) = await s.ListAsync();
        if (names is null)
        {
            await FailAsync("list", why!);
            return 1;
        }

        if (names.Count == 0)
        {
            await OutAsync("no files to re-encrypt\n");
            return 0;
        }

        if (names.Count > Maxfiles)
        {
            await FailAsync("list", "too many files");
            return 1;
        }

        var plain = new byte[names.Count][];
        var heads = new Sc2head[names.Count];
        var blobs = new byte[names.Count][];
        Keycache oldkc = new(), newkc = new();
        byte[] salt = new byte[Sc2.Saltlen];
        try
        {
            for (int i = 0; i < names.Count; i++)
            {
                (byte[]? blob, why) = await s.ReadAsync(names[i]);
                why ??= Openblob(blob!, oldpass, oldkc, out plain[i], out heads[i]);
                if (why is not null)
                {
                    await FailAsync(names[i], why);
                    return 1;
                }
            }

            // Stryker disable once Statement : the old key is wiped so no copy of it outlives the opening, which no output shows
            oldkc.Drop();
            Authsrv.Genrandom(salt);
            for (int i = 0; i < names.Count; i++)
            {
                Sc2head h = heads[i].Clone();
                h.Epoch++;
                h.Rev++;
                salt.CopyTo(h.Salt, 0);
                Authsrv.Genrandom(h.Nonce);
                why = Cachedkey(newkc, h, newpass, out byte[] key) ?? Sc2.SealKey(h, key, plain[i], out blobs[i]);

                // Stryker disable once Block,Statement : a file that opened has KDF parameters in bounds and a plaintext that fits, so the new key derives and the file seals
                if (why is not null)
                {
                    await FailAsync(names[i], why);
                    return 1;
                }

                heads[i] = h;
            }

            for (int i = 0; i < names.Count; i++)
            {
                why = await s.WriteAsync(names[i], blobs[i]);
                if (why is not null)
                {
                    await FailAsync(names[i], why);
                    if (i > 0)
                    {
                        await FailAsync(null, "the files listed above as re-encrypted use the new password; the rest still use the old one");
                    }

                    return 1;
                }

                await OutAsync($"re-encrypted {names[i]} epoch {heads[i].Epoch}\n");
            }

            return 0;
        }

        // Stryker disable all : the plaintexts and keys are wiped so no copy of them outlives passwd, which no output shows
        finally
        {
            foreach (byte[]? p in plain)
            {
                if (p is not null)
                {
                    CryptographicOperations.ZeroMemory(p);
                }
            }

            oldkc.Drop();
            newkc.Drop();
        }

        // Stryker restore all
    }

    private async Task<byte[]> ReadallAsync()
    {
        var bytes = new List<byte>();
        for (ReadOnlyMemory<byte> b; !(b = await process.ReadAsync(0, 8192)).IsEmpty;)
        {
            bytes.AddRange(b.Span);
        }

        byte[] all = [.. bytes];

        // Stryker disable once Statement : the list's copy is wiped so no copy of the plaintext outlives the read, which no output shows
        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(bytes));
        return all;
    }

    private async Task UsageAsync()
    {
        await ErrAsync(
            "usage: secstore2 [-d root] [-u user] [-P pass] [-N newpass] [-e epoch] cmd [name]\n" +
            "  list                 list files and metadata\n" +
            "  get name             decrypt a file to stdout\n" +
            "  put name             encrypt stdin into a file (store's password)\n" +
            "  verify name          decrypt and check a file\n" +
            "  digest name          print the BLAKE2b-256 digest\n" +
            "  passwd               re-encrypt every file with a new password\n" +
            "  init                 create the store directories\n" +
            "passwords are prompted for; -P and -N are for scripts\n");
        Done(2);
    }

    private Task FailAsync(string? what, string why) => ErrAsync(what is null ? $"secstore2: {why}\n" : $"secstore2: {what}: {why}\n");

    private Task OutAsync(string s) => WriteAsync(1, Encoding.UTF8.GetBytes(s));

    private Task ErrAsync(string s) => WriteAsync(2, Encoding.UTF8.GetBytes(s));

    private async Task WriteAsync(int fd, byte[] b)
    {
        try
        {
            await process.WriteAsync(fd, b);
        }
        catch (SyscallException)
        {
        }
    }

    private void Done(int rc) => process.Exits(rc != 0 ? "error" : string.Empty);

    // The key for the last header seen: files written under one password epoch share a salt,
    // so a store usually costs one Argon2id run.
    private sealed class Keycache
    {
        public Sc2head? Kdf { get; set; }

        public byte[] Key { get; } = new byte[Sc2.Keylen];

        // Stryker disable once Block : no cache is used after it is dropped, and its wipe no output shows
        public void Drop()
        {
            Kdf = null;

            // Stryker disable once Statement : the key is wiped so no copy of it outlives its use, which no output shows
            CryptographicOperations.ZeroMemory(Key);
        }
    }
}
