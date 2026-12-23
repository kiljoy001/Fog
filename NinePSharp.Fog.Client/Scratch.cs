using NinePSharp.Constants;
using NinePSharp.Fog.Gefs;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Client;

// fog's scratch store: a gefs store of the machine's user, made on first use. Each session is
// served a fork of its main, never the machine's files: a fork seeded with a copy of the working
// directory, or blank. The fork is kept when the session ends, so what the host did is there to
// be looked at, and nothing reaches the machine's files but what the user agrees to copy back.
internal sealed class Scratch : IDisposable
{
    // 1 GiB of 16 KiB blocks; a seed holds at most a quarter of it.
    internal const long Blocks = 1L << 16;
    internal const long SeedLimit = 256L << 20;
    internal const int SeedEntries = 100_000;

    private const uint Directory = 0x80000000;
    private const uint Executable = 0b001_001_001;

    private readonly GefsServer server;
    private readonly string user;

    private Scratch(GefsServer server, string path, string user)
    {
        this.server = server;
        this.user = user;
        Path = path;
    }

    internal string Path { get; }

    public void Dispose()
    {
        server.Sync();
        server.Dispose();
    }

    // The store at path, reamed if there is none. A store another fog holds open is refused as the
    // file is, as gefs opens its device for itself alone.
    internal static Scratch Open(string path, string user, TimeProvider clock)
    {
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        Func<string, string, bool> inGroup = (member, group) => member == group;
        GefsServer server = File.Exists(path)
            ? GefsServer.Open(path, inGroup, clock)
            : GefsServer.Create(path, Blocks, GefsServer.Arenas(Blocks), user, inGroup, clock);
        return new Scratch(server, path, user);
    }

    // A fork of main for one session, named rcpu.N for the first N free: blank, or seeded with a
    // copy of the directory and its seed kept as rcpu.N.seed, which the changes are judged by.
    internal async Task<Fork> ForkAsync(string? directory, CancellationToken ct)
    {
        string label = Label();
        var fork = new Fork(server.Attach(label, user), label, user);
        if (directory is not null)
        {
            await SeedAsync(fork, new DirectoryInfo(directory), ct);
            server.Snap(label, label + ".seed", mutable: false);
            server.Sync();
            fork.Seed = new Fork(server.Attach(label + ".seed", user), label + ".seed", user);
        }

        return fork;
    }

    // The directory's files and directories, copied without following a link out of it: a link,
    // a device, a name gefs refuses or a file that cannot be read is left out, and said so. More
    // than the seed's limits is refused before anything is copied.
    private static async Task SeedAsync(Fork fork, DirectoryInfo directory, CancellationToken ct)
    {
        long total = 0;
        int entries = 0;
        foreach (FileSystemInfo entry in Walk(directory))
        {
            total += entry is FileInfo file ? file.Length : 0;
            if (total > SeedLimit || ++entries > SeedEntries)
            {
                throw new InvalidOperationException($"{directory.FullName} holds more than {SeedLimit >> 20} MiB or {SeedEntries} files; fog -b starts from a blank scratch fork");
            }
        }

        fork.SeedRoot = directory.FullName;
        await CopyInAsync(fork, fork.Fs.Root, directory, ct);
    }

    private static async Task CopyInAsync(Fork fork, ResourceHandle into, DirectoryInfo directory, CancellationToken ct)
    {
        foreach (FileSystemInfo entry in Entries(directory))
        {
            ct.ThrowIfCancellationRequested();
            FileStream? source = null;
            if (entry is FileInfo file)
            {
                try
                {
                    source = file.OpenRead();
                }
                catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
                {
                    fork.Left.Add(System.IO.Path.GetRelativePath(fork.SeedRoot!, entry.FullName));
                    continue;
                }
            }

            await using FileStream? opened = source;
            ResourceOpenHandle open;
            try
            {
                open = await fork.Fs.CreateAndOpenAsync(
                    into,
                    entry.Name,
                    entry is DirectoryInfo ? Directory | 0b111_111_101 : Mode((FileInfo)entry),
                    entry is DirectoryInfo ? NinePConstants.OREAD : NinePConstants.OWRITE,
                    fork.Context(),
                    ct);
            }
            catch (ResourceCreateRejectedException)
            {
                // A name gefs refuses, as one too long or with a control character in it.
                fork.Left.Add(System.IO.Path.GetRelativePath(fork.SeedRoot!, entry.FullName));
                continue;
            }

            if (entry is DirectoryInfo sub)
            {
                await fork.Fs.ClunkAsync(open, fork.Context(), ct);
                await CopyInAsync(fork, open.Resource, sub, ct);
                continue;
            }

            try
            {
                byte[] buffer = new byte[1 << 14];
                ulong at = 0;
                for (int n; (n = await source!.ReadAsync(buffer, ct)) > 0; at += (ulong)n)
                {
                    await fork.Fs.WriteAsync(open, at, buffer.AsMemory(0, n), fork.Context(), ct);
                }
            }
            finally
            {
                await fork.Fs.ClunkAsync(open, fork.Context(), ct);
            }
        }
    }

    // A directory's entries a seed copies: directories and regular files, and no link.
    private static IEnumerable<FileSystemInfo> Entries(DirectoryInfo directory)
        => directory.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
            .Where(e => e.LinkTarget is null && (e is DirectoryInfo || (e.Attributes & (FileAttributes.Device | FileAttributes.ReparsePoint)) == 0))
            .OrderBy(e => e.Name, StringComparer.Ordinal);

    private static IEnumerable<FileSystemInfo> Walk(DirectoryInfo directory)
    {
        foreach (FileSystemInfo entry in Entries(directory))
        {
            yield return entry;
            if (entry is DirectoryInfo sub)
            {
                foreach (FileSystemInfo inner in Walk(sub))
                {
                    yield return inner;
                }
            }
        }
    }

    // The file's mode as gefs keeps it: rw for all, and executable where the machine's is.
    private static uint Mode(FileInfo file)
        => 0b110_110_100 | (!OperatingSystem.IsWindows() && (file.UnixFileMode & UnixFileMode.UserExecute) != 0 ? Executable : 0);

    private string Label()
    {
        for (int n = 1; ; n++)
        {
            try
            {
                server.Snap("main", $"rcpu.{n}", mutable: true);
                server.Sync();
                return $"rcpu.{n}";
            }
            catch (GefsException taken) when (taken.Message.EndsWith("already exists", StringComparison.Ordinal))
            {
            }
        }
    }
}
