using System.Security.Cryptography.X509Certificates;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Interfaces;
using NinePSharp.Messages;
using NinePSharp.Parser;
using NinePSharp.Server;

namespace NinePSharp.Fog.Server;

/// <summary>
/// 9P2000 over a Fog Kernel process namespace. The process owns the bind/mount table;
/// this adapter only maps fids to paths and open descriptors and translates async
/// process syscalls into 9P replies. It is separate from FogNinePDispatcher because
/// FogFileTree is synchronous and browser WebAssembly cannot block on a task.
/// </summary>
public sealed class FogKernelDispatcher : INinePFSDispatcher, INinePSessionLifecycle
{
    private readonly Process process;
    private readonly string root;
    private readonly IFogAttachPolicy policy;
    private readonly uint maximumMessageSize;
    private readonly object gate = new();
    private readonly Dictionary<string, Session> sessions = new(StringComparer.Ordinal);
    private readonly HashSet<string> opened = new(StringComparer.Ordinal);

    public FogKernelDispatcher(Process process, string root, IFogAttachPolicy policy, uint maximumMessageSize = 65560)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentException.ThrowIfNullOrEmpty(root);
        ArgumentNullException.ThrowIfNull(policy);
        if (maximumMessageSize < 256)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumMessageSize));
        }

        this.process = process;
        this.root = root.TrimEnd('/');
        if (this.root.Length == 0)
        {
            this.root = "/";
        }

        this.policy = policy;
        this.maximumMessageSize = maximumMessageSize;
    }

    public IReadOnlyList<string> Opened
    {
        get
        {
            lock (gate)
            {
                return opened.Order(StringComparer.Ordinal).ToArray();
            }
        }
    }

    public async Task<object> DispatchAsync(string sessionId, NinePMessage message, NinePDialect dialect, X509Certificate2? certificate = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(sessionId);
        ArgumentNullException.ThrowIfNull(message);

        if (message is NinePMessage.MsgTversion version)
        {
            return await VersionAsync(sessionId, version.Item, dialect, certificate);
        }

        Session? session;
        lock (gate)
        {
            sessions.TryGetValue(sessionId, out session);
        }

        if (session is null || !session.Ready)
        {
            return new Rerror(Payload(message)?.Tag ?? NinePConstants.NoTag, "not-ready");
        }

        try
        {
            if (message is not NinePMessage.MsgTattach)
            {
                policy.Check(session.Principal!, certificate);
            }

            return await HandleAsync(session, message);
        }
        catch (FogException error)
        {
            return new Rerror(Payload(message)?.Tag ?? NinePConstants.NoTag, error.Code);
        }
        catch (SyscallException error)
        {
            return new Rerror(Payload(message)?.Tag ?? NinePConstants.NoTag, error.Message);
        }
        catch (Exception error)
        {
            return new Rerror(Payload(message)?.Tag ?? NinePConstants.NoTag, error.Message);
        }
    }

    public async Task CloseSessionAsync(string sessionId)
    {
        Session? session;
        lock (gate)
        {
            if (!sessions.Remove(sessionId, out session))
            {
                return;
            }
        }

        await CloseAllAsync(session);
    }

    private static ISerializable? Payload(NinePMessage message) => message switch
    {
        NinePMessage.MsgTversion m => m.Item, NinePMessage.MsgTauth m => m.Item, NinePMessage.MsgTattach m => m.Item,
        NinePMessage.MsgTflush m => m.Item, NinePMessage.MsgTwalk m => m.Item, NinePMessage.MsgTopen m => m.Item,
        NinePMessage.MsgTcreate m => m.Item, NinePMessage.MsgTread m => m.Item, NinePMessage.MsgTwrite m => m.Item,
        NinePMessage.MsgTclunk m => m.Item, NinePMessage.MsgTremove m => m.Item, NinePMessage.MsgTstat m => m.Item,
        NinePMessage.MsgTwstat m => m.Item, _ => null,
    };

    private async Task<object> VersionAsync(string sessionId, Tversion request, NinePDialect dialect, X509Certificate2? certificate)
    {
        if (request.MSize < 256)
        {
            return new Rerror(request.Tag, "invalid-request");
        }

        Session session;
        lock (gate)
        {
            if (!sessions.TryGetValue(sessionId, out session!))
            {
                session = new Session();
                sessions.Add(sessionId, session);
            }
        }

        await CloseAllAsync(session);
        session.MessageSize = Math.Min(request.MSize, maximumMessageSize);
        session.Ready = true;
        session.Principal = null;
        if (!request.Version.StartsWith("9P2000", StringComparison.Ordinal))
        {
            session.Ready = false;
            return new Rversion(request.Tag, session.MessageSize, "unknown");
        }

        _ = dialect;
        _ = certificate;
        return new Rversion(request.Tag, session.MessageSize, "9P2000");
    }

    private async Task<object> HandleAsync(Session session, NinePMessage message)
    {
        switch (message)
        {
            case NinePMessage.MsgTattach attach:
                return await AttachAsync(session, attach.Item);
            case NinePMessage.MsgTwalk walk:
                return await WalkAsync(session, walk.Item);
            case NinePMessage.MsgTopen open:
                return await OpenAsync(session, open.Item);
            case NinePMessage.MsgTread read:
                return await ReadAsync(session, read.Item);
            case NinePMessage.MsgTwrite write:
                return await WriteAsync(session, write.Item);
            case NinePMessage.MsgTclunk clunk:
                return await ClunkAsync(session, clunk.Item);
            case NinePMessage.MsgTstat stat:
                return await StatAsync(session, stat.Item);
            case NinePMessage.MsgTcreate create:
                return await CreateAsync(session, create.Item);
            case NinePMessage.MsgTremove remove:
                return await RemoveAsync(session, remove.Item);
            case NinePMessage.MsgTwstat wstat:
                return await WStatAsync(session, wstat.Item);
            case NinePMessage.MsgTflush flush:
                return new Rflush(flush.Item.Tag);
            case NinePMessage.MsgTauth auth:
                return new Rerror(auth.Item.Tag, "authentication not required");
            default:
                // Stryker disable once NullCoalescing : Payload returns non-null only for the request messages HandleAsync dispatches, so the default arm only sees reply or extension messages with no payload
                return new Rerror(Payload(message)?.Tag ?? NinePConstants.NoTag, "unsupported 9P message");
        }
    }

    private async Task<object> AttachAsync(Session session, Tattach request)
    {
        if (request.Afid != NinePConstants.NoFid || request.Fid == NinePConstants.NoFid || session.Fids.ContainsKey(request.Fid))
        {
            return new Rerror(request.Tag, "busy");
        }

        FogPrincipal principal = policy.Attach(request.Uname, request.Aname, null);
        Stat stat = await process.StatAsync(root);
        session.Principal = principal;
        session.Fids[request.Fid] = new Fid(root);
        return new Rattach(request.Tag, stat.Qid);
    }

    private async Task<object> WalkAsync(Session session, Twalk request)
    {
        if (!session.Fids.TryGetValue(request.Fid, out Fid? source) || source.Open)
        {
            return new Rerror(request.Tag, "invalid-request");
        }

        if (request.NewFid != request.Fid && session.Fids.ContainsKey(request.NewFid))
        {
            return new Rerror(request.Tag, "busy");
        }

        string path = source.Path;
        var qids = new List<Qid>();
        foreach (string name in request.Wname)
        {
            path = Child(path, name);
            Stat stat;
            try
            {
                stat = await process.StatAsync(path);
            }
            catch (SyscallException)
            {
                break;
            }

            qids.Add(stat.Qid);
        }

        if (qids.Count == request.Wname.Length)
        {
            _ = await process.StatAsync(path);
            session.Fids[request.NewFid] = new Fid(path);
        }

        return new Rwalk(request.Tag, qids.ToArray());
    }

    private async Task<object> OpenAsync(Session session, Topen request)
    {
        if (!session.Fids.TryGetValue(request.Fid, out Fid? fid) || fid.Open)
        {
            return new Rerror(request.Tag, "busy");
        }

        Stat stat = await process.StatAsync(fid.Path);
        int fd = await process.OpenAsync(fid.Path, request.Mode);
        fid.Fd = fd;
        fid.Open = true;
        fid.Directory = (stat.Mode & 0x80000000U) != 0;
        lock (gate)
        {
            opened.Add(Relative(fid.Path));
        }

        return new Ropen(request.Tag, stat.Qid, session.MessageSize - 24);
    }

    private async Task<object> ReadAsync(Session session, Tread request)
    {
        if (!session.Fids.TryGetValue(request.Fid, out Fid? fid) || !fid.Open)
        {
            return new Rerror(request.Tag, "not-open");
        }

        uint count = Math.Min(request.Count, session.MessageSize - 11);
        if (fid.Directory)
        {
            fid.DirectoryBytes ??= await DirectoryBytesAsync(fid.Fd);
            byte[] bytes = fid.DirectoryBytes;
            int offset = (int)Math.Min(request.Offset, (ulong)bytes.Length);
            int length = (int)Math.Min(count, (ulong)(bytes.Length - offset));
            return new Rread(request.Tag, bytes.AsMemory(offset, length));
        }

        ReadOnlyMemory<byte> data = await process.PReadAsync(fid.Fd, (int)count, (long)request.Offset);
        return new Rread(request.Tag, data);
    }

    private async Task<object> WriteAsync(Session session, Twrite request)
    {
        if (!session.Fids.TryGetValue(request.Fid, out Fid? fid) || !fid.Open || fid.Directory)
        {
            return new Rerror(request.Tag, "not-open");
        }

        int written = await process.PWriteAsync(fid.Fd, request.Data, (long)request.Offset);
        return new Rwrite(request.Tag, (uint)written);
    }

    private async Task<object> ClunkAsync(Session session, Tclunk request)
    {
        if (!session.Fids.Remove(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "invalid-request");
        }

        await CloseAsync(fid);
        return new Rclunk(request.Tag);
    }

    private async Task<object> StatAsync(Session session, Tstat request)
    {
        if (!session.Fids.TryGetValue(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "invalid-request");
        }

        Stat stat = fid.Open ? await process.FStatAsync(fid.Fd) : await process.StatAsync(fid.Path);
        return new Rstat(request.Tag, stat);
    }

    private async Task<object> CreateAsync(Session session, Tcreate request)
    {
        if (!session.Fids.TryGetValue(request.Fid, out Fid? fid) || fid.Open)
        {
            return new Rerror(request.Tag, "busy");
        }

        string path = Child(fid.Path, request.Name);
        int fd = await process.CreateAsync(path, request.Mode, request.Perm);
        Stat stat = await process.StatAsync(path);
        fid.Path = path;
        fid.Fd = fd;
        fid.Open = true;
        fid.Directory = (stat.Mode & 0x80000000U) != 0;
        fid.DirectoryBytes = null;
        lock (gate)
        {
            opened.Add(Relative(path));
        }

        return new Rcreate(request.Tag, stat.Qid, session.MessageSize - 24);
    }

    private async Task<object> RemoveAsync(Session session, Tremove request)
    {
        if (!session.Fids.Remove(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "invalid-request");
        }

        await CloseAsync(fid);
        await process.RemoveAsync(fid.Path);
        return new Rremove(request.Tag);
    }

    private async Task<object> WStatAsync(Session session, Twstat request)
    {
        if (!session.Fids.TryGetValue(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "invalid-request");
        }

        await process.WStatAsync(fid.Path, request.Stat);
        return new Rwstat(request.Tag);
    }

    private async Task<byte[]> DirectoryBytesAsync(int fd)
    {
        IReadOnlyList<Stat> entries = await process.DirReadAsync(fd);
        var bytes = new List<byte>();
        foreach (Stat stat in entries)
        {
            byte[] record = new byte[stat.Size];
            int offset = 0;
            stat.WriteTo(record, ref offset);
            bytes.AddRange(record);
        }

        return bytes.ToArray();
    }

    private async Task CloseAllAsync(Session session)
    {
        foreach (Fid fid in session.Fids.Values)
        {
            await CloseAsync(fid);
        }

        session.Fids.Clear();
    }

    private async Task CloseAsync(Fid fid)
    {
        if (fid.Open)
        {
            // Stryker disable once Boolean : every caller removes or clears the fid after closing it, so the flag only guards a double close that cannot happen
            fid.Open = false;
            await process.CloseAsync(fid.Fd);
        }
    }

    private string Relative(string path) =>
        path == root ? "/" : path.StartsWith(root + "/", StringComparison.Ordinal) ? path[(root.Length + 1)..] : path;

    private string Child(string directory, string name)
    {
        if (name == ".")
        {
            return directory;
        }

        if (name == "..")
        {
            if (directory == root)
            {
                return root;
            }

            int slash = directory.LastIndexOf('/');
            return slash <= 0 ? "/" : directory[..slash];
        }

        return directory == "/" ? "/" + name : directory + "/" + name;
    }

    private sealed class Session
    {
        public uint MessageSize { get; set; } = 8192;

        public bool Ready { get; set; }

        public FogPrincipal? Principal { get; set; }

        public Dictionary<uint, Fid> Fids { get; } = new();
    }

    private sealed class Fid(string path)
    {
        public string Path { get; set; } = path;

        public bool Directory { get; set; }

        public int Fd { get; set; }

        public bool Open { get; set; }

        public byte[]? DirectoryBytes { get; set; }
    }
}
