using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Commands;

// Inferno's export, as emu/port/exportfs.c: the tree under one directory of a process's namespace
// served over a descriptor, each fid a name in that namespace walked from the directory, never
// above it, and each open fid a descriptor of the process. The process shares the namespace of
// the one that exported, so a mount made there after the export is seen through it.
public sealed class ExportFs
{
    private const string Interrupted = "interrupted";

    private readonly Process process;
    private readonly string root;
    private readonly Srv fs;

    public ExportFs(Process process, int fd, string root)
    {
        this.process = process;
        this.root = root;
        fs = new Srv
        {
            Argv0 = "export",
            Infd = fd,
            Outfd = fd,
            Attach = AttachAsync,
            Walk = WalkAsync,
            Open = r => Later(r, OpenAsync),
            Create = r => Later(r, CreateAsync),
            Read = r => Later(r, ReadAsync),
            Write = r => Later(r, WriteAsync),
            Remove = RemoveAsync,
            Stat = StatAsync,
            Wstat = WstatAsync,
            Flush = FlushAsync,
            DestroyFid = Destroy,
        };
    }

    // The tree served until the connection ends, as the process; the requests that may block, a
    // read of a pipe or an open of a wait file, are answered when they finish, so others go on.
    public Task ServeAsync() => Task.Run(async () =>
    {
        Srv.Enter(process);
        await fs.ServeAsync();
    });

    private static string Join(string path, string name) => path == "/" ? "/" + name : path + "/" + name;

    private static string Parent(string path) => path.LastIndexOf('/') is int at and > 0 ? path[..at] : "/";

    private static Node NodeOf(Fid fid) => (Node)fid.Aux!;

    private async Task AttachAsync(Req r)
    {
        try
        {
            Stat stat = await process.StatAsync(root);
            r.Fid!.Aux = new Node(root);
            r.Fid.Qid = r.Qid = stat.Qid;
            await fs.RespondAsync(r, null);
        }
        catch (SyscallException error)
        {
            await fs.RespondAsync(r, error.Message);
        }
    }

    // Each name walked in turn from the fid's; .. at the exported directory stays there, as
    // exportfs's walk of .. at its root does. A walk that fails at its first name fails, and one
    // that fails later walks as far as it got.
    private async Task WalkAsync(Req r)
    {
        if (r.Fid == r.Newfid && r.Wname.Length > 1)
        {
            await fs.RespondAsync(r, "lib9p: unused documented feature not implemented");
            return;
        }

        string path = NodeOf(r.Fid!).Path;
        string? error = null;
        foreach (string name in r.Wname)
        {
            string next = name == ".." ? (path == root ? root : Parent(path)) : Join(path, name);
            try
            {
                Stat stat = await process.StatAsync(next);
                r.Wqid.Add(stat.Qid);
                path = next;
            }
            catch (SyscallException failed)
            {
                error = failed.Message;
                break;
            }
        }

        if (r.Wqid.Count == r.Wname.Length)
        {
            r.Newfid!.Aux = new Node(path);
        }

        await fs.RespondAsync(r, error);
    }

    // A request that may block answered when it is done, its flush cancelling it.
    private Task Later(Req r, Func<Req, CancellationToken, Task<string?>> call)
    {
        var cancel = new CancellationTokenSource();
        r.Aux = cancel;
        _ = Task.Run(async () =>
        {
            string? error;
            try
            {
                error = await call(r, cancel.Token);
            }
            catch (OperationCanceledException)
            {
                error = Interrupted;
            }
            catch (SyscallException failed)
            {
                error = failed.Message;
            }

            await fs.RespondAsync(r, error);
            cancel.Dispose();
        });
        return Task.CompletedTask;
    }

    private async Task<string?> OpenAsync(Req r, CancellationToken cancellationToken)
    {
        Node node = NodeOf(r.Fid!);
        int fd = await process.OpenAsync(node.Path, ((Topen)r.Ifcall).Mode);
        await Opened(r, node, fd);
        return null;
    }

    private async Task<string?> CreateAsync(Req r, CancellationToken cancellationToken)
    {
        var t = (Tcreate)r.Ifcall;
        Node node = NodeOf(r.Fid!);
        string path = Join(node.Path, t.Name);
        int fd = await process.CreateAsync(path, t.Mode, t.Perm);
        node.Path = path;
        await Opened(r, node, fd);
        return null;
    }

    // An open descriptor kept on the fid; a directory's entries read once, for its reads to
    // answer from.
    private async Task Opened(Req r, Node node, int fd)
    {
        node.Fd = fd;
        Stat stat = await process.FStatAsync(fd);
        r.Qid = stat.Qid;
        r.Iounit = (uint)Math.Max(0, await process.IoUnitAsync(fd));
        if ((stat.Qid.Type & QidType.QTDIR) != 0)
        {
            var entries = new List<Stat>();
            for (IReadOnlyList<Stat> some; (some = await process.DirReadAsync(fd)).Count > 0;)
            {
                entries.AddRange(some);
            }

            node.Entries = entries;
        }
    }

    private async Task<string?> ReadAsync(Req r, CancellationToken cancellationToken)
    {
        Node node = NodeOf(r.Fid!);
        if (node.Entries is { } entries)
        {
            Srv.Dirread(r, i => i < entries.Count ? entries[i] : null);
            return null;
        }

        r.Data = (await process.PReadAsync(node.Fd, (int)r.Count, (long)r.Offset, cancellationToken)).ToArray();
        return null;
    }

    private async Task<string?> WriteAsync(Req r, CancellationToken cancellationToken)
    {
        r.Rcount = (uint)await process.PWriteAsync(NodeOf(r.Fid!).Fd, r.Data, (long)r.Offset, cancellationToken);
        return null;
    }

    private async Task RemoveAsync(Req r)
    {
        string? error = null;
        try
        {
            await process.RemoveAsync(NodeOf(r.Fid!).Path);
        }
        catch (SyscallException failed)
        {
            error = failed.Message;
        }

        await fs.RespondAsync(r, error);
    }

    private async Task StatAsync(Req r)
    {
        try
        {
            Node node = NodeOf(r.Fid!);
            r.D = node.Fd >= 0 ? await process.FStatAsync(node.Fd) : await process.StatAsync(node.Path);
            await fs.RespondAsync(r, null);
        }
        catch (SyscallException error)
        {
            await fs.RespondAsync(r, error.Message);
        }
    }

    // A wstat of the fid's file; a new name renames it within its directory, so the fid's name
    // follows it.
    private async Task WstatAsync(Req r)
    {
        try
        {
            Node node = NodeOf(r.Fid!);
            if (node.Fd >= 0)
            {
                await process.FWStatAsync(node.Fd, r.D);
            }
            else
            {
                await process.WStatAsync(node.Path, r.D);
            }

            if (r.D.Name.Length > 0 && node.Path != root)
            {
                node.Path = Join(Parent(node.Path), r.D.Name);
            }

            await fs.RespondAsync(r, null);
        }
        catch (SyscallException error)
        {
            await fs.RespondAsync(r, error.Message);
        }
    }

    // A flush cancels the request it names, and is answered once that one is.
    private Task FlushAsync(Req r)
    {
        if (r.Oldreq!.Aux is CancellationTokenSource cancel)
        {
            try
            {
                cancel.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The request was answered as the flush came.
            }
        }

        return fs.RespondAsync(r, null);
    }

    // A fid let go closes its descriptor.
    private void Destroy(Fid fid)
    {
        if (fid.Aux is Node { Fd: >= 0 } node)
        {
            _ = CloseAsync(node.Fd);
        }
    }

    private async Task CloseAsync(int fd)
    {
        try
        {
            await process.CloseAsync(fd);
        }
        catch (Exception error) when (error is SyscallException or ObjectDisposedException or InvalidOperationException)
        {
            // The process ended first, closing it.
        }
    }

    private sealed class Node(string path)
    {
        public string Path { get; set; } = path;

        public int Fd { get; set; } = -1;

        public List<Stat>? Entries { get; set; }
    }
}
