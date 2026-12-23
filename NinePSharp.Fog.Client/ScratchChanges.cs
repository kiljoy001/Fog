using NinePSharp.Constants;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Client;

// What a session changed in its fork, judged against the seed, and copying it to the machine's
// directory the fork was seeded from. A copy goes only where the seed came from: no name may climb
// out or name a drive, no directory on the way may be a link, and nothing is written over that
// the machine itself changed since the seed.
internal static class ScratchChanges
{
    internal static async Task<List<ScratchChange>> FindAsync(Fork fork, CancellationToken ct)
    {
        var changes = new List<ScratchChange>();
        await CompareAsync(fork, fork.Fs.Root, fork.Seed!.Fs.Root, string.Empty, changes, ct);
        return changes;
    }

    // The changes copied into the directory, each that cannot be refused with why; what was copied
    // is given.
    internal static async Task<(List<ScratchChange> Copied, List<(ScratchChange Change, string Why)> Refused)> CopyAsync(
        Fork fork, IReadOnlyList<ScratchChange> changes, string directory, CancellationToken ct)
    {
        string root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(directory));
        var copied = new List<ScratchChange>();
        var refused = new List<(ScratchChange, string)>();
        IEnumerable<ScratchChange> ordered = changes.Where(c => c.Kind != 'd').OrderBy(c => Depth(c.Path))
            .Concat(changes.Where(c => c.Kind == 'd').OrderByDescending(c => Depth(c.Path)));
        foreach (ScratchChange change in ordered)
        {
            ct.ThrowIfCancellationRequested();
            if (Target(root, change.Path) is not { } target)
            {
                refused.Add((change, "not a name under the directory"));
                continue;
            }

            if (await ConflictAsync(fork, change, target, ct) is { } why)
            {
                refused.Add((change, why));
                continue;
            }

            switch (change.Kind, change.IsDirectory)
            {
                case ('a', true):
                    System.IO.Directory.CreateDirectory(target);
                    break;
                case ('d', true):
                    if (System.IO.Directory.EnumerateFileSystemEntries(target).Any())
                    {
                        refused.Add((change, "the directory is not empty"));
                        continue;
                    }

                    System.IO.Directory.Delete(target);
                    break;
                case ('d', false):
                    File.Delete(target);
                    break;
                default:
                    (byte[] data, uint mode) = await ReadAsync(fork, (await HandleAsync(fork, change.Path, ct))!, ct);
                    await File.WriteAllBytesAsync(target, data, ct);
                    if (!OperatingSystem.IsWindows())
                    {
                        UnixFileMode m = File.GetUnixFileMode(target);
                        const UnixFileMode Exec = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
                        File.SetUnixFileMode(target, (mode & 0b001_000_000) != 0 ? m | UnixFileMode.UserExecute : m & ~Exec);
                    }

                    break;
            }

            copied.Add(change);
        }

        return (copied, refused);
    }

    // The machine's path for a fork's, or null when a name could climb out, name a drive or a
    // device's name, or pass through a link.
    internal static string? Target(string root, string path) => Target(root, path, OperatingSystem.IsWindows());

    // As Windows reads a name: a colon names a drive or a stream, a backslash separates, and a
    // trailing dot or blank is dropped, so another file is named.
    internal static string? Target(string root, string path, bool windows)
    {
        string at = root;
        foreach (string name in path.Split('/'))
        {
            if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 ||
                (windows && (name.Contains(':') || name.Contains('\\') || name.EndsWith('.') || name.EndsWith(' '))))
            {
                return null;
            }

            if (new FileInfo(at).LinkTarget is not null)
            {
                return null;
            }

            at = System.IO.Path.Join(at, name);
        }

        string full = System.IO.Path.GetFullPath(at);
        return full.StartsWith(root + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal) && new FileInfo(full).LinkTarget is null ? full : null;
    }

    // Why the machine's file is not as the seed had it, if it is not: copied over, the machine's own
    // change would be lost.
    private static async Task<string?> ConflictAsync(Fork fork, ScratchChange change, string target, CancellationToken ct)
    {
        bool exists = File.Exists(target) || System.IO.Directory.Exists(target);
        if (change.Kind == 'a')
        {
            return exists ? "it was made on the machine too" : null;
        }

        if (!exists || System.IO.Directory.Exists(target) != change.IsDirectory)
        {
            return "it was changed on the machine too";
        }

        if (change.IsDirectory)
        {
            return null;
        }

        (byte[] seeded, _) = await ReadAsync(fork.Seed!, (await HandleAsync(fork.Seed!, change.Path, ct))!, ct);
        return Same(seeded, await File.ReadAllBytesAsync(target, ct)) ? null : "it was changed on the machine too";
    }

    private static async Task CompareAsync(Fork fork, ResourceHandle now, ResourceHandle seed, string path, List<ScratchChange> changes, CancellationToken ct)
    {
        Dictionary<string, ResourceHandle> before = (await fork.Seed!.Fs.ReadDirectoryAsync(seed, ct)).ToDictionary(e => e.Name, e => e.Handle, StringComparer.Ordinal);
        foreach (ResourceDirectoryEntry entry in (await fork.Fs.ReadDirectoryAsync(now, ct)).OrderBy(e => e.Name, StringComparer.Ordinal))
        {
            string at = path.Length == 0 ? entry.Name : $"{path}/{entry.Name}";
            bool directory = IsDirectory(entry.Handle);
            if (!before.Remove(entry.Name, out ResourceHandle? was) || IsDirectory(was) != directory)
            {
                if (was is not null)
                {
                    await RemovedAsync(fork.Seed!, was, at, changes, ct);
                }

                await AddedAsync(fork, entry.Handle, at, changes, ct);
            }
            else if (directory)
            {
                await CompareAsync(fork, entry.Handle, was, at, changes, ct);
            }
            else if (!Same((await ReadAsync(fork, entry.Handle, ct)).Data, (await ReadAsync(fork.Seed!, was, ct)).Data))
            {
                changes.Add(new ScratchChange('m', at, false));
            }
        }

        foreach ((string name, ResourceHandle gone) in before.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            await RemovedAsync(fork.Seed!, gone, path.Length == 0 ? name : $"{path}/{name}", changes, ct);
        }
    }

    private static async Task AddedAsync(Fork fork, ResourceHandle handle, string path, List<ScratchChange> changes, CancellationToken ct)
    {
        bool directory = IsDirectory(handle);
        changes.Add(new ScratchChange('a', path, directory));
        if (directory)
        {
            foreach (ResourceDirectoryEntry entry in (await fork.Fs.ReadDirectoryAsync(handle, ct)).OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                await AddedAsync(fork, entry.Handle, $"{path}/{entry.Name}", changes, ct);
            }
        }
    }

    private static async Task RemovedAsync(Fork seed, ResourceHandle handle, string path, List<ScratchChange> changes, CancellationToken ct)
    {
        bool directory = IsDirectory(handle);
        changes.Add(new ScratchChange('d', path, directory));
        if (directory)
        {
            foreach (ResourceDirectoryEntry entry in (await seed.Fs.ReadDirectoryAsync(handle, ct)).OrderBy(e => e.Name, StringComparer.Ordinal))
            {
                await RemovedAsync(seed, entry.Handle, $"{path}/{entry.Name}", changes, ct);
            }
        }
    }

    private static async Task<ResourceHandle?> HandleAsync(Fork fork, string path, CancellationToken ct)
    {
        ResourceHandle? at = fork.Fs.Root;
        foreach (string name in path.Split('/'))
        {
            at = at is null ? null : await fork.Fs.WalkAsync(at, name, ct);
        }

        return at;
    }

    private static async Task<(byte[] Data, uint Mode)> ReadAsync(Fork fork, ResourceHandle handle, CancellationToken ct)
    {
        ResourceStat stat = await fork.Fs.StatAsync(handle, ct);
        ResourceOpenHandle open = await fork.Fs.OpenAsync(handle, NinePConstants.OREAD, fork.Context(), ct);
        try
        {
            var data = new MemoryStream();
            for (ulong at = 0; at < stat.Length;)
            {
                ReadOnlyMemory<byte> got = await fork.Fs.ReadAsync(open, at, 1 << 16, ct);
                if (got.Length == 0)
                {
                    break;
                }

                data.Write(got.Span);
                at += (ulong)got.Length;
            }

            return (data.ToArray(), stat.Mode);
        }
        finally
        {
            await fork.Fs.ClunkAsync(open, fork.Context(), ct);
        }
    }

    private static bool IsDirectory(ResourceHandle handle) => (handle.Type & QidType.QTDIR) != 0;

    private static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);

    private static int Depth(string path) => path.Count(c => c == '/');
}
