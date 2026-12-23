using NinePSharp.Constants;
using NinePSharp.Fog.Gefs;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using NinePSharp.Server.FileSystem;
using NinePSharp.Server.Identity;

namespace NinePSharp.Fog.Client;

// A file of the session's scratch fork, served at /root as a node of the export's tree. Every
// change is gefs's own: names are checked as gefs checks them, .. at the fork's root is the root,
// and no name reaches a file of the machine, as nothing here opens one.
internal sealed class GefsNode : INinePNode
{
    // A fork's qid paths, marked apart from those of the export's own files, which count from 1 as
    // gefs's do: an open that truncates finds its file by the qid it answers with.
    internal const ulong Mark = 1UL << 63;

    private const uint Directory = 0x80000000;

    private readonly Fork fork;
    private readonly ResourceHandle handle;

    internal GefsNode(Fork fork, ResourceHandle handle, string name)
    {
        this.fork = fork;
        this.handle = handle;
        Name = name;
        fork.Seen(handle);
    }

    public string Name { get; }

    public IUser User => IdentityProvider.GetUser("root");

    public IGroup Group => IdentityProvider.GetGroup("root");

    public Stat GetStat(NinePDialect dialect)
    {
        ResourceStat s = fork.Fs.StatAsync(handle, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        return new Stat(
            0,
            0,
            0,
            new Qid(handle.Type, handle.Version, handle.Identity.Path | Mark),
            s.Mode,
            s.AccessTime,
            s.ModificationTime,
            (s.Mode & Directory) != 0 ? 0 : s.Length,
            Name,
            s.User,
            s.Group,
            s.LastModifier,
            dialect);
    }

    public async Task<byte[]> ReadAsync(ulong offset, uint count, CancellationToken ct)
    {
        ResourceOpenHandle open = await fork.Fs.OpenAsync(handle, NinePConstants.OREAD, fork.Context(), ct);
        try
        {
            return (await fork.Fs.ReadAsync(open, offset, count, ct)).ToArray();
        }
        finally
        {
            await fork.Fs.ClunkAsync(open, fork.Context(), ct);
        }
    }

    public async Task<uint> WriteAsync(ulong offset, byte[] data, CancellationToken ct)
    {
        ResourceOpenHandle open = await fork.Fs.OpenAsync(handle, NinePConstants.OWRITE, fork.Context(), ct);
        try
        {
            return await fork.Fs.WriteAsync(open, offset, data, fork.Context(), ct);
        }
        finally
        {
            await fork.Fs.ClunkAsync(open, fork.Context(), ct);
        }
    }

    public async Task<INinePNode?> WalkAsync(string name, CancellationToken ct)
        => await fork.Fs.WalkAsync(handle, name, ct) is { } next
            ? new GefsNode(fork, next, name == ".." ? (await fork.Fs.StatAsync(next, ct)).Name : name)
            : null;

    public async Task<IEnumerable<INinePNode>> ReaddirAsync(CancellationToken ct)
        => (await fork.Fs.ReadDirectoryAsync(handle, ct)).Select(e => (INinePNode)new GefsNode(fork, e.Handle, e.Name)).ToList();

    public async Task<INinePNode> CreateAsync(string name, uint perm, byte mode, CancellationToken ct)
    {
        ResourceOpenHandle open = await fork.Fs.CreateAndOpenAsync(handle, name, perm, mode, fork.Context(), ct);
        await fork.Fs.ClunkAsync(open, fork.Context(), ct);
        return new GefsNode(fork, open.Resource, name);
    }

    public async Task RemoveAsync(string name, CancellationToken ct)
    {
        ResourceHandle child = await fork.Fs.WalkAsync(handle, name, ct) ?? throw new IOException("file does not exist");
        await fork.Fs.RemoveAsync(child, null, fork.Context(), ct);
    }

    public async Task WstatAsync(Stat stat, CancellationToken ct)
        => await fork.Fs.WStatAsync(
            handle,
            new ResourceWStat(stat.Type, stat.Dev, stat.Qid.Path == ulong.MaxValue ? stat.Qid : new Qid(stat.Qid.Type, stat.Qid.Version, stat.Qid.Path & ~Mark), stat.Mode, stat.Atime, stat.Mtime, stat.Length, stat.Name ?? string.Empty, stat.Uid ?? string.Empty, stat.Gid ?? string.Empty, stat.Muid ?? string.Empty, stat.Size),
            fork.Context(),
            ct);

    public Task SymlinkAsync(string name, string target, CancellationToken ct) => throw new NotSupportedException("permission denied");

    public Task<string> ReadlinkAsync(CancellationToken ct) => throw new NotSupportedException("permission denied");

    public Task LinkAsync(string name, INinePNode target, CancellationToken ct) => throw new NotSupportedException("permission denied");

    public Task<Rlerror> LockAsync(Tlock msg, CancellationToken ct) => throw new NotSupportedException("permission denied");

    public Task<Rgetlock> GetlockAsync(Tgetlock msg, CancellationToken ct) => throw new NotSupportedException("permission denied");

    public Task<Rxattrwalk> XattrwalkAsync(Txattrwalk msg, CancellationToken ct) => throw new NotSupportedException("permission denied");

    public Task<Rxattrcreate> XattrcreateAsync(Txattrcreate msg, CancellationToken ct) => throw new NotSupportedException("permission denied");
}
