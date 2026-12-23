using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Client;
using NinePSharp.Fog.Rc.Tests.Support;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// fog's scratch store: what a seed copies of the working directory and what it leaves out, the
// labels its forks are kept by, and the end of a session, where the user is asked before anything
// the host changed reaches the machine.
public sealed class ScratchTests : IDisposable
{
    private readonly string local = System.IO.Directory.CreateTempSubdirectory("fog-local-").FullName;
    private readonly TempScratch scratch = new();
    private readonly MemoryStream errors = new();

    public void Dispose()
    {
        scratch.Dispose();
        foreach (string path in System.IO.Directory.EnumerateFileSystemEntries(local, "*", SearchOption.AllDirectories))
        {
            if (!OperatingSystem.IsWindows() && new FileInfo(path).LinkTarget is null)
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        System.IO.Directory.Delete(local, recursive: true);
    }

    // A seed copies the directory's files and directories, their bytes and whether they are
    // executable; a name gefs refuses and a file that cannot be read are left out, and named.
    [Fact]
    public async Task ASeedCopiesWhatItCanAndNamesWhatItLeftOut()
    {
        System.IO.Directory.CreateDirectory(Path.Combine(local, "sub", "deeper"));
        File.WriteAllBytes(Path.Combine(local, "sub", "deeper", "big"), [.. Enumerable.Range(0, 40000).Select(i => (byte)i)]);
        File.WriteAllText(Path.Combine(local, "run"), "#!/bin/rc\n");
        File.SetUnixFileMode(Path.Combine(local, "run"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.WriteAllText(Path.Combine(local, "bad\u0001name"), "a name gefs refuses");
        File.WriteAllText(Path.Combine(local, "locked"), "unreadable");
        File.SetUnixFileMode(Path.Combine(local, "locked"), UnixFileMode.None);

        Fork fork = await scratch.ForkAsync(local);
        Assert.Equal(["bad\u0001name", "locked"], fork.Left.Order(StringComparer.Ordinal));
        Assert.Equal(["run", "sub"], (await Names(fork, fork.Fs.Root)).Order(StringComparer.Ordinal));
        ResourceHandle run = (await fork.Fs.WalkAsync(fork.Fs.Root, "run", CancellationToken.None))!;
        Assert.Equal(0b111_111_101u, (await fork.Fs.StatAsync(run, CancellationToken.None)).Mode & 0b111_111_111);
        ResourceHandle big = (await Walk(fork, "sub", "deeper", "big"))!;
        Assert.Equal(File.ReadAllBytes(Path.Combine(local, "sub", "deeper", "big")), await ReadAsync(fork, big));
        Assert.Equal("rcpu.1.seed", fork.Seed!.Label);
        Assert.Empty(await ScratchChanges.FindAsync(fork, CancellationToken.None));
    }

    // More bytes than the seed's limit, or more files, is refused before anything is copied, and
    // names -b.
    [Fact]
    public async Task ASeedPastItsLimitIsRefused()
    {
        using (FileStream sparse = File.Create(Path.Combine(local, "huge")))
        {
            sparse.SetLength(Scratch.SeedLimit + 1);
        }

        Assert.Contains("fog -b", (await Assert.ThrowsAsync<InvalidOperationException>(() => scratch.ForkAsync(local))).Message, StringComparison.Ordinal);
        File.Delete(Path.Combine(local, "huge"));
        using (FileStream exact = File.Create(Path.Combine(local, "exact")))
        {
            exact.SetLength(4096);
        }

        Assert.Equal(["exact"], await Names(await scratch.ForkAsync(local), null));
    }

    [Fact]
    public async Task ASeedOfTooManyFilesIsRefused()
    {
        string many = System.IO.Directory.CreateDirectory(Path.Combine(local, "many")).FullName;
        for (int i = 0; i < Scratch.SeedEntries; i++)
        {
            File.Create(Path.Combine(many, i.ToString(System.Globalization.CultureInfo.InvariantCulture))).Dispose();
        }

        Assert.Contains("fog -b", (await Assert.ThrowsAsync<InvalidOperationException>(() => scratch.ForkAsync(local))).Message, StringComparison.Ordinal);
    }

    // A fork is kept after the session, so the next session's is the next label, in a store fog
    // opens again.
    [Fact]
    public async Task ForksAreKeptAcrossSessions()
    {
        File.WriteAllText(Path.Combine(local, "kept"), "seeded");
        Fork first = await scratch.ForkAsync(local);
        await WriteAsync(first, (await first.Fs.WalkAsync(first.Fs.Root, "kept", CancellationToken.None))!, "changed");
        scratch.Reopen();
        Fork second = await scratch.ForkAsync();
        Assert.Equal("rcpu.2", second.Label);
        Fork third = await scratch.ForkAsync(local);
        Assert.Equal("rcpu.3", third.Label);
        Assert.Equal("seeded", Encoding.UTF8.GetString(await ReadAsync(third, (await third.Fs.WalkAsync(third.Fs.Root, "kept", CancellationToken.None))!)));
    }

    // The end of a seeded session lists what changed and asks; "y" copies it, an executable kept
    // executable and a removed file removed.
    [Fact]
    public async Task AYesCopiesTheChangesBack()
    {
        File.WriteAllText(Path.Combine(local, "old"), "to go");
        Fork fork = await scratch.ForkAsync(local);
        await fork.Fs.RemoveAsync((await fork.Fs.WalkAsync(fork.Fs.Root, "old", CancellationToken.None))!, null, fork.Context(), CancellationToken.None);
        ResourceOpenHandle made = await fork.Fs.CreateAndOpenAsync(fork.Fs.Root, "tool", 0b111_101_101, NinePConstants.OWRITE, fork.Context(), CancellationToken.None);
        await fork.Fs.WriteAsync(made, 0, "#!/bin/rc\n"u8.ToArray(), fork.Context(), CancellationToken.None);
        await fork.Fs.ClunkAsync(made, fork.Context(), CancellationToken.None);
        await MakeDirectoryAsync(fork, "dir");

        await Rcpu.FinishAsync(Machine("y\n"), scratch.Store, fork, CancellationToken.None);
        Assert.Equal($"fog: the session changed rcpu.1:\n\ta dir/\n\ta tool\n\td old\ncopy these to {local}? (y, n) fog: the session's files are kept as rcpu.1 in {scratch.Path}\n", Errors());
        Assert.False(File.Exists(Path.Combine(local, "old")));
        Assert.True(System.IO.Directory.Exists(Path.Combine(local, "dir")));
        Assert.Equal("#!/bin/rc\n", File.ReadAllText(Path.Combine(local, "tool")));
        Assert.NotEqual(UnixFileMode.None, File.GetUnixFileMode(Path.Combine(local, "tool")) & UnixFileMode.UserExecute);
    }

    // A file made executable in the fork no longer is once the host takes that away.
    [Fact]
    public async Task ACopiedFileIsExecutableOnlyAsTheForkHasIt()
    {
        File.WriteAllText(Path.Combine(local, "tool"), "#!/bin/rc\n");
        File.SetUnixFileMode(Path.Combine(local, "tool"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Fork fork = await scratch.ForkAsync(local);
        await WriteAsync(fork, (await fork.Fs.WalkAsync(fork.Fs.Root, "tool", CancellationToken.None))!, "echo changed\n");
        ResourceHandle tool = (await fork.Fs.WalkAsync(fork.Fs.Root, "tool", CancellationToken.None))!;
        await fork.Fs.WStatAsync(tool, ResourceWStat.Unchanged() with { Mode = 0b110_100_100 }, fork.Context(), CancellationToken.None);
        await Rcpu.FinishAsync(Machine("yes\n"), scratch.Store, fork, CancellationToken.None);
        Assert.Equal("echo changed\n", File.ReadAllText(Path.Combine(local, "tool")));
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(Path.Combine(local, "tool")) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute));
    }

    // Anything but a yes copies nothing; no answer at all ends the prompt's line.
    [Theory]
    [InlineData("n\n", "")]
    [InlineData("\n", "")]
    [InlineData(" no\n", "")]
    [InlineData(null, "\n")]
    public async Task AnythingButAYesCopiesNothing(string? answer, string ending)
    {
        Fork fork = await scratch.ForkAsync(local);
        await MakeDirectoryAsync(fork, "made");
        await Rcpu.FinishAsync(Machine(answer), scratch.Store, fork, CancellationToken.None);
        Assert.Equal($"fog: the session changed rcpu.1:\n\ta made/\ncopy these to {local}? (y, n) {ending}fog: the session's files are kept as rcpu.1 in {scratch.Path}\n", Errors());
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(local));
    }

    // What could not be copied is named with why; what could, is.
    [Fact]
    public async Task WhatCannotBeCopiedIsNamed()
    {
        System.IO.Directory.CreateDirectory(Path.Combine(local, "full"));
        Fork fork = await scratch.ForkAsync(local);
        await MakeDirectoryAsync(fork, "made");
        await fork.Fs.RemoveAsync((await fork.Fs.WalkAsync(fork.Fs.Root, "full", CancellationToken.None))!, null, fork.Context(), CancellationToken.None);
        File.WriteAllText(Path.Combine(local, "full", "since"), "made on the machine");
        System.IO.Directory.CreateDirectory(Path.Combine(local, "made"));
        await Rcpu.FinishAsync(Machine("y\n"), scratch.Store, fork, CancellationToken.None);
        Assert.Contains("fog: not copied: full: the directory is not empty\n", Errors(), StringComparison.Ordinal);
        Assert.Contains("fog: not copied: made: it was made on the machine too\n", Errors(), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(local, "full", "since")));
    }

    // A file the machine removed, or made a directory, while the session changed it is the machine's.
    [Fact]
    public async Task AFileTheMachineRemovedOrReplacedIsNotCopiedOver()
    {
        File.WriteAllText(Path.Combine(local, "gone"), "seeded");
        File.WriteAllText(Path.Combine(local, "replaced"), "seeded");
        System.IO.Directory.CreateDirectory(Path.Combine(local, "stays"));
        Fork fork = await scratch.ForkAsync(local);
        await WriteAsync(fork, (await fork.Fs.WalkAsync(fork.Fs.Root, "gone", CancellationToken.None))!, "changed");
        await WriteAsync(fork, (await fork.Fs.WalkAsync(fork.Fs.Root, "replaced", CancellationToken.None))!, "changed");
        await fork.Fs.RemoveAsync((await fork.Fs.WalkAsync(fork.Fs.Root, "stays", CancellationToken.None))!, null, fork.Context(), CancellationToken.None);
        File.Delete(Path.Combine(local, "gone"));
        File.Delete(Path.Combine(local, "replaced"));
        System.IO.Directory.CreateDirectory(Path.Combine(local, "replaced"));
        List<ScratchChange> changes = await ScratchChanges.FindAsync(fork, CancellationToken.None);
        var (copied, refused) = await ScratchChanges.CopyAsync(fork, changes, local, CancellationToken.None);
        Assert.Equal(["d stays/"], copied.Select(c => $"{c.Kind} {c.Path}{(c.IsDirectory ? "/" : string.Empty)}"));
        Assert.Equal(["gone: it was changed on the machine too", "replaced: it was changed on the machine too"], refused.Select(r => $"{r.Change.Path}: {r.Why}").Order(StringComparer.Ordinal));
        Assert.False(File.Exists(Path.Combine(local, "gone")));
        Assert.False(System.IO.Directory.Exists(Path.Combine(local, "stays")));
    }

    // A directory that became a file in the fork, and a file that became a directory, are each a
    // removal and an addition; nothing changed is nothing listed, and a blank session lists nothing.
    [Fact]
    public async Task AReplacementIsARemovalAndAnAddition()
    {
        System.IO.Directory.CreateDirectory(Path.Combine(local, "was-dir"));
        File.WriteAllText(Path.Combine(local, "was-dir", "inner"), "x");
        File.WriteAllText(Path.Combine(local, "was-file"), "x");
        File.WriteAllText(Path.Combine(local, "same"), "x");
        Fork fork = await scratch.ForkAsync(local);
        ResourceHandle wasDir = (await fork.Fs.WalkAsync(fork.Fs.Root, "was-dir", CancellationToken.None))!;
        await fork.Fs.RemoveAsync((await fork.Fs.WalkAsync(wasDir, "inner", CancellationToken.None))!, null, fork.Context(), CancellationToken.None);
        await fork.Fs.RemoveAsync(wasDir, null, fork.Context(), CancellationToken.None);
        await fork.Fs.RemoveAsync((await fork.Fs.WalkAsync(fork.Fs.Root, "was-file", CancellationToken.None))!, null, fork.Context(), CancellationToken.None);
        ResourceOpenHandle file = await fork.Fs.CreateAndOpenAsync(fork.Fs.Root, "was-dir", 0b110_110_110, NinePConstants.OWRITE, fork.Context(), CancellationToken.None);
        await fork.Fs.ClunkAsync(file, fork.Context(), CancellationToken.None);
        ResourceHandle dir = await MakeDirectoryAsync(fork, "was-file");
        ResourceOpenHandle inner = await fork.Fs.CreateAndOpenAsync(dir, "inner", 0b110_110_110, NinePConstants.OWRITE, fork.Context(), CancellationToken.None);
        await fork.Fs.ClunkAsync(inner, fork.Context(), CancellationToken.None);

        Assert.Equal(
            ["d was-dir/", "d was-dir/inner", "a was-dir", "d was-file", "a was-file/", "a was-file/inner"],
            (await ScratchChanges.FindAsync(fork, CancellationToken.None)).Select(c => $"{c.Kind} {c.Path}{(c.IsDirectory ? "/" : string.Empty)}"));

        Fork blank = await scratch.ForkAsync();
        await MakeDirectoryAsync(blank, "made");
        await Rcpu.FinishAsync(Machine("y\n"), scratch.Store, blank, CancellationToken.None);
        Assert.Equal($"fog: the session's files are kept as rcpu.2 in {scratch.Path}\n", Errors());
        Assert.False(System.IO.Directory.Exists(Path.Combine(local, "made")));
    }

    [Fact]
    public async Task ASessionThatChangedNothingAsksNothing()
    {
        File.WriteAllText(Path.Combine(local, "same"), "x");
        Fork fork = await scratch.ForkAsync(local);
        await Rcpu.FinishAsync(Machine("y\n"), scratch.Store, fork, CancellationToken.None);
        Assert.Equal($"fog: the session's files are kept as rcpu.1 in {scratch.Path}\n", Errors());
    }

    private static async Task<ResourceHandle?> Walk(Fork fork, params string[] names)
    {
        ResourceHandle? at = fork.Fs.Root;
        foreach (string name in names)
        {
            at = at is null ? null : await fork.Fs.WalkAsync(at, name, CancellationToken.None);
        }

        return at;
    }

    private static async Task<List<string>> Names(Fork fork, ResourceHandle? directory)
        => [.. (await fork.Fs.ReadDirectoryAsync(directory ?? fork.Fs.Root, CancellationToken.None)).Select(e => e.Name)];

    private static async Task<byte[]> ReadAsync(Fork fork, ResourceHandle file)
    {
        ResourceOpenHandle open = await fork.Fs.OpenAsync(file, NinePConstants.OREAD, fork.Context(), CancellationToken.None);
        var all = new MemoryStream();
        for (ulong at = 0; ;)
        {
            ReadOnlyMemory<byte> got = await fork.Fs.ReadAsync(open, at, 8192, CancellationToken.None);
            if (got.Length == 0)
            {
                break;
            }

            all.Write(got.Span);
            at += (ulong)got.Length;
        }

        await fork.Fs.ClunkAsync(open, fork.Context(), CancellationToken.None);
        return all.ToArray();
    }

    private static async Task WriteAsync(Fork fork, ResourceHandle file, string text)
    {
        ResourceOpenHandle open = await fork.Fs.OpenAsync(file, NinePConstants.OWRITE | NinePConstants.OTRUNC, fork.Context(), CancellationToken.None);
        await fork.Fs.WriteAsync(open, 0, Encoding.UTF8.GetBytes(text), fork.Context(), CancellationToken.None);
        await fork.Fs.ClunkAsync(open, fork.Context(), CancellationToken.None);
    }

    private static async Task<ResourceHandle> MakeDirectoryAsync(Fork fork, string name)
    {
        ResourceOpenHandle open = await fork.Fs.CreateAndOpenAsync(fork.Fs.Root, name, 0x80000000 | 0b111_111_101, NinePConstants.OREAD, fork.Context(), CancellationToken.None);
        await fork.Fs.ClunkAsync(open, fork.Context(), CancellationToken.None);
        return open.Resource;
    }

    private string Errors() => Encoding.UTF8.GetString(errors.ToArray());

    // The machine, its terminal giving the answer once.
    private Local Machine(string? answer)
    {
        string? given = answer;
        return new()
        {
            Input = Stream.Null,
            Output = Stream.Null,
            Error = errors,
            Directory = local,
            Environment = _ => null,
            LoginName = "glenda",
            ReadPassword = (_, _) => ValueTask.FromResult<string?>(null),
            ReadConsole = _ =>
            {
                string? line = given;
                given = null;
                return ValueTask.FromResult(line);
            },
            WriteConsole = (_, _) => ValueTask.CompletedTask,
            Scratch = scratch.Path,
        };
    }
}
