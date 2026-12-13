using System.Text;
using System.Text.Json;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Server;

/// <summary>
/// The page user drive: the ram directory served at /n/local is mirrored from
/// and to an OPFS folder, so the guest keeps normal file semantics while the
/// data survives a reload.
/// </summary>
public static class LocalDrive
{
    public const string RelativePath = "ram/n/local";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<IReadOnlyList<DriveEntry>> SnapshotAsync(
        Process process,
        string root,
        CancellationToken cancellationToken = default)
    {
        var entries = new List<DriveEntry>();
        await WalkAsync(process, DrivePath(root), string.Empty, entries, cancellationToken);
        return entries.ToArray();
    }

    public static async Task RestoreAsync(
        Process process,
        string root,
        IReadOnlyList<DriveEntry> entries,
        CancellationToken cancellationToken = default)
    {
        foreach (DriveEntry entry in entries)
        {
            Validate(entry.Path);
        }

        string drive = DrivePath(root);
        await ClearAsync(process, drive, cancellationToken);
        await EnsureDirectoryAsync(process, drive, cancellationToken);
        foreach (DriveEntry entry in entries)
        {
            string directory = DirectoryOf(entry.Path);
            await EnsureDirectoryPathAsync(process, drive, directory, cancellationToken);
            await WriteAllAsync(process, Combine(drive, entry.Path), entry.Data, cancellationToken);
        }
    }

    public static async Task PersistAsync(
        Process process,
        string root,
        IDriveStore store,
        CancellationToken cancellationToken = default)
    {
        await store.ReplaceAsync(await SnapshotAsync(process, root, cancellationToken), cancellationToken);
    }

    public static Rerror PersistFailure(ushort tag, Exception error)
        => new(tag, $"drive persist failed: {error.Message}");

    public static async Task<string> ExportAsync(
        Process process,
        string root,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<DriveEntry> entries = await SnapshotAsync(process, root, cancellationToken);
        DriveExportRow[] rows = entries
            .Select(entry => new DriveExportRow(entry.Path, Convert.ToBase64String(entry.Data)))
            .ToArray();
        return JsonSerializer.Serialize(rows, JsonOptions);
    }

    public static async Task ImportAsync(
        Process process,
        string root,
        string json,
        CancellationToken cancellationToken = default)
    {
        DriveExportRow[]? rows = JsonSerializer.Deserialize<DriveExportRow[]>(json, JsonOptions);
        if (rows is null)
        {
            throw new ArgumentException("drive archive has no entries", nameof(json));
        }

        DriveEntry[] entries = rows
            .Select(row => new DriveEntry(row.Path, Convert.FromBase64String(row.Data)))
            .ToArray();
        await RestoreAsync(process, root, entries, cancellationToken);
    }

    internal static async Task WriteAllAsync(
        Process process,
        string path,
        byte[] data,
        CancellationToken cancellationToken)
    {
        int fd;
        try
        {
            fd = await process.OpenAsync(path, NinePConstants.OWRITE | NinePConstants.OTRUNC);
        }
        catch (SyscallException)
        {
            fd = await process.CreateAsync(path, NinePConstants.OWRITE, 0b110_100_100);
        }

        try
        {
            await process.WriteAsync(fd, data, cancellationToken);
        }

        // Stryker disable once Block : closing is cleanup; the descriptor is not observable from the model
        finally
        {
            // Stryker disable once Statement : closing is cleanup; the descriptor is not observable from the model
            await process.CloseAsync(fd);
        }
    }

    internal static string Combine(string left, string right)
    {
        string name = right.Trim('/');
        return left.Length == 0 ? name : left + "/" + name;
    }

    private static async Task WalkAsync(
        Process process,
        string directory,
        string relative,
        List<DriveEntry> entries,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Stat> stats;
        try
        {
            int fd = await process.OpenAsync(directory, NinePConstants.OREAD);
            try
            {
                stats = await process.DirReadAsync(fd);
            }

            // Stryker disable once Block : closing is cleanup; the descriptor is not observable from the model
            finally
            {
                // Stryker disable once Statement : closing is cleanup; the descriptor is not observable from the model
                await process.CloseAsync(fd);
            }
        }
        catch (SyscallException)
        {
            return;
        }

        foreach (Stat stat in stats)
        {
            string child = Combine(relative, stat.Name);
            if ((stat.Mode & 0x80000000U) != 0)
            {
                await WalkAsync(process, Combine(directory, stat.Name), child, entries, cancellationToken);
            }
            else
            {
                string file = Combine(directory, stat.Name);
                byte[] data = await ReadAllAsync(process, file, cancellationToken);
                entries.Add(new DriveEntry(child, data));
            }
        }
    }

    private static async Task ClearAsync(Process process, string directory, CancellationToken cancellationToken)
    {
        IReadOnlyList<Stat> stats;
        try
        {
            int fd = await process.OpenAsync(directory, NinePConstants.OREAD);
            try
            {
                stats = await process.DirReadAsync(fd);
            }

            // Stryker disable once Block : closing is cleanup; the descriptor is not observable from the model
            finally
            {
                // Stryker disable once Statement : closing is cleanup; the descriptor is not observable from the model
                await process.CloseAsync(fd);
            }
        }
        catch (SyscallException)
        {
            return;
        }

        foreach (Stat stat in stats)
        {
            string child = Combine(directory, stat.Name);
            if ((stat.Mode & 0x80000000U) != 0)
            {
                await ClearAsync(process, child, cancellationToken);
            }

            await process.RemoveAsync(child);
        }
    }

    private static async Task EnsureDirectoryPathAsync(
        Process process,
        string drive,
        string relative,
        CancellationToken cancellationToken)
    {
        string current = drive;
        foreach (string name in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Combine(current, name);
            await EnsureDirectoryAsync(process, current, cancellationToken);
        }
    }

    private static async Task EnsureDirectoryAsync(Process process, string path, CancellationToken cancellationToken)
    {
        try
        {
            Stat stat = await process.StatAsync(path);
            if ((stat.Mode & 0x80000000U) != 0)
            {
                return;
            }

            throw new ArgumentException($"drive path is a file: {path}", nameof(path));
        }
        catch (SyscallException)
        {
        }

        await process.CreateAsync(path, NinePConstants.OREAD, 0x800001FFU);
    }

    private static async Task<byte[]> ReadAllAsync(Process process, string path, CancellationToken cancellationToken)
    {
        int fd = await process.OpenAsync(path, NinePConstants.OREAD);
        try
        {
            var data = new List<byte>();
            while (true)
            {
                ReadOnlyMemory<byte> chunk = await process.ReadAsync(fd, 8192, cancellationToken);

                // Stryker disable once Block : removing this return would loop forever on the empty read
                if (chunk.IsEmpty)
                {
                    return data.ToArray();
                }

                data.AddRange(chunk.ToArray());
            }
        }

        // Stryker disable once Block : closing is cleanup; the descriptor is not observable from the model
        finally
        {
            // Stryker disable once Statement : closing is cleanup; the descriptor is not observable from the model
            await process.CloseAsync(fd);
        }
    }

    private static void Validate(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            throw new ArgumentException("drive path is empty", nameof(path));
        }

        foreach (string name in path.Split('/'))
        {
            if (name.Length == 0 || name is "." or "..")
            {
                throw new ArgumentException($"drive path escapes the drive: {path}", nameof(path));
            }
        }
    }

    private static string DrivePath(string root)
        => Combine(root.TrimEnd('/'), RelativePath);

    private static string DirectoryOf(string path)
    {
        // Stryker disable once String : GetDirectoryName never returns null for a validated relative path
        return Path.GetDirectoryName(path) ?? string.Empty;
    }
}
