using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Commands;

// hellatablet's store.c with sc2os.c's Plan 9 half: a user's secstore2 files at
// <root>/<user>/<name>. Names are [A-Za-z0-9._-] with no leading dot, so the store's own files,
// .name.tmp.<pid> and .name.old, are never a stored name and listings pass them over.
public sealed class Sc2store(Process process, string root, string user)
{
    private const int Rootmax = 1024;
    private const int Pathmax = 1200;
    private const uint Dirmode = (uint)NinePConstants.FileMode9P.DMDIR | 0b111_000_000;
    private const uint Filemode = 0b110_000_000;

    public string User => user;

    public static bool Validname(string name)
    {
        if (name.Length == 0 || name[0] == '.' || name.Length > Sc2.Namemax)
        {
            return false;
        }

        foreach (char c in name)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c != '.' && c != '_' && c != '-')
            {
                return false;
            }
        }

        return true;
    }

    // dir/name as dir/.name<suffix>.
    public static string? Hidden(string path, string suffix)
    {
        int slash = path.LastIndexOf('/');
        string hidden = $"{path[..(slash + 1)]}.{path[(slash + 1)..]}{suffix}";
        return Encoding.UTF8.GetByteCount(hidden) >= Pathmax ? null : hidden;
    }

    // Makes the root and the user's directory, each part of the path that is missing mode 0700.
    public async Task<string?> OpenAsync()
    {
        if (root.Length == 0 || user.Length == 0)
        {
            return "empty store root or user";
        }

        if (Encoding.UTF8.GetByteCount(root) >= Rootmax || Encoding.UTF8.GetByteCount(user) > Sc2.Ownermax)
        {
            return "store root or user too long";
        }

        return await MkdirpAsync(root) ?? await MkdirpAsync($"{root}/{user}");
    }

    public string? Path(string name, out string path)
    {
        path = $"{root}/{user}/{name}";
        if (!Validname(name))
        {
            return "invalid store file name";
        }

        return Encoding.UTF8.GetByteCount(path) + 1 > Pathmax ? "store path too long" : null;
    }

    // The names of the stored files, and a name whose only copy is .name.old, as the name.
    public async Task<(List<string>? Names, string? Why)> ListAsync()
    {
        int fd;
        try
        {
            fd = await process.OpenAsync($"{root}/{user}", NinePConstants.OREAD);
        }
        catch (SyscallException)
        {
            return (null, "cannot open directory");
        }

        var names = new List<string>();
        try
        {
            for (IReadOnlyList<Stat> d; (d = await process.DirReadAsync(fd)).Count > 0;)
            {
                foreach (Stat s in d)
                {
                    if (Validname(s.Name))
                    {
                        names.Add(s.Name);
                    }
                    else if (await OldnameAsync(s.Name) is { } name)
                    {
                        names.Add(name);
                    }
                }
            }
        }
        catch (SyscallException)
        {
            return (null, "directory read failed");
        }
        finally
        {
            await process.CloseAsync(fd);
        }

        return (names, null);
    }

    // The file, or its .name.old when a write was cut short after moving it aside.
    public async Task<(byte[]? Blob, string? Why)> ReadAsync(string name)
    {
        if (Path(name, out string path) is { } why)
        {
            return (null, why);
        }

        (byte[]? blob, string? err) = await ReadfileAsync(path);
        if (blob is null && Hidden(path, ".old") is { } old && (await ReadfileAsync(old)).Blob is { } kept)
        {
            return (kept, null);
        }

        return (blob, err);
    }

    // Plan 9 cannot rename onto a file, so the old file becomes .name.old before the new one,
    // written to .name.tmp.<pid>, takes its name, and .name.old goes only after.
    public async Task<string?> WriteAsync(string name, byte[] blob)
    {
        if (Path(name, out string path) is { } why)
        {
            return why;
        }

        if (Hidden(path, $".tmp.{process.Pid}") is not { } tmp || Hidden(path, ".old") is not { } old)
        {
            return "path too long";
        }

        await RemoveAsync(tmp);
        int fd;
        try
        {
            fd = await process.CreateAsync(tmp, NinePConstants.OWRITE | NinePConstants.OEXCL, Filemode);
        }
        catch (SyscallException)
        {
            return "cannot create temporary file";
        }

        bool written = await WriteallAsync(fd, blob);
        await process.CloseAsync(fd);
        if (!written)
        {
            await RemoveAsync(tmp);
            return "write failed";
        }

        if (await ExistsAsync(path))
        {
            await RemoveAsync(old);
            if (!await RenameAsync(path, old))
            {
                await RemoveAsync(tmp);
                return "cannot move the old file aside";
            }
        }

        if (!await RenameAsync(tmp, path))
        {
            await RenameAsync(old, path);
            await RemoveAsync(tmp);
            return "cannot install file";
        }

        await RemoveAsync(old);
        return null;
    }

    private static string Base(string path) => path[(path.LastIndexOf('/') + 1)..];

    private async Task<string?> OldnameAsync(string entry)
    {
        if (entry.Length < 6 || entry[0] != '.' || !entry.EndsWith(".old", StringComparison.Ordinal))
        {
            return null;
        }

        string name = entry[1..^4];
        if (Path(name, out string path) is not null || await ExistsAsync(path))
        {
            return null;
        }

        return name;
    }

    private async Task<(byte[]? Blob, string? Why)> ReadfileAsync(string path)
    {
        int fd;
        try
        {
            fd = await process.OpenAsync(path, NinePConstants.OREAD);
        }
        catch (SyscallException)
        {
            return (null, "cannot open file");
        }

        try
        {
            var bytes = new List<byte>();
            for (ReadOnlyMemory<byte> b; !(b = await process.ReadAsync(fd, 8192)).IsEmpty;)
            {
                bytes.AddRange(b.Span);
                if (bytes.Count > Sc2.Maxfile)
                {
                    return (null, "file too large");
                }
            }

            return ([.. bytes], null);
        }
        catch (SyscallException)
        {
            return (null, "read failed");
        }
        finally
        {
            await process.CloseAsync(fd);
        }
    }

    // sc2_writefd: a write can take less than it is given.
    private async Task<bool> WriteallAsync(int fd, byte[] blob)
    {
        try
        {
            for (int done = 0, w; done < blob.Length; done += w)
            {
                w = await process.WriteAsync(fd, blob.AsMemory(done));
                if (w <= 0)
                {
                    return false;
                }
            }

            return true;
        }
        catch (SyscallException)
        {
            return false;
        }
    }

    private async Task<string?> MkdirpAsync(string path)
    {
        for (int i = 1; i <= path.Length; i++)
        {
            if (i == path.Length || path[i] == '/')
            {
                if (!await MkoneAsync(path[..i]))
                {
                    return "cannot create directory";
                }
            }
        }

        return null;
    }

    // A directory, or what is there already if it is one, as sc2os.c's mkone: what is there is
    // looked at first, since a create over a file truncates it.
    private async Task<bool> MkoneAsync(string path)
    {
        try
        {
            return ((await process.StatAsync(path)).Mode & (uint)NinePConstants.FileMode9P.DMDIR) != 0;
        }
        catch (SyscallException)
        {
        }

        try
        {
            await process.CloseAsync(await process.CreateAsync(path, NinePConstants.OREAD | NinePConstants.OEXCL, Dirmode));
            return true;
        }
        catch (SyscallException)
        {
            return false;
        }
    }

    private async Task<bool> ExistsAsync(string path)
    {
        try
        {
            await process.StatAsync(path);
            return true;
        }
        catch (SyscallException)
        {
            return false;
        }
    }

    private async Task RemoveAsync(string path)
    {
        try
        {
            await process.RemoveAsync(path);
        }
        catch (SyscallException)
        {
        }
    }

    private async Task<bool> RenameAsync(string from, string to)
    {
        Stat d = Process.NullDir;
        try
        {
            await process.WStatAsync(from, new Stat(0, d.Type, d.Dev, d.Qid, d.Mode, d.Atime, d.Mtime, d.Length, Base(to), d.Uid, d.Gid, d.Muid));
            return true;
        }
        catch (SyscallException)
        {
            return false;
        }
    }
}
