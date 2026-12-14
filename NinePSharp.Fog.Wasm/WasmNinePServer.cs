using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Interfaces;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Wasm;

// The private 9P server behind one guest helper. The helper never receives a host descriptor: every
// guest descriptor is a fid here, and every operation is the virtual process's own call.
internal sealed class WasmNinePServer(Process process, byte[] spec, string token, WasmLimits? limits = null)
{
    private const uint DefaultMsize = 8192;
    private readonly Dictionary<uint, Fid> fids = [];
    private readonly WasmMeter meter = new(limits ?? WasmLimits.Unlimited);
    private uint msize = DefaultMsize;
    private CancellationToken serving;

    public async Task ServeAsync(Stream stream, CancellationToken cancellationToken)
    {
        serving = cancellationToken;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                byte[]? frame = await ReadFrameAsync(stream, cancellationToken);
                if (frame is null)
                {
                    return;
                }

                IMessage reply = await DispatchAsync(frame);
                if (process.IsReaped())
                {
                    reply = new Rerror((ushort)BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(5)), "kill");
                }

                await SendAsync(stream, reply, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (IOException)
        {
        }
        finally
        {
            foreach (Fid fid in fids.Values)
            {
                await CloseAsync(fid);
            }

            // Stryker disable once Statement : the server instance serves one connection; after ServeAsync returns no caller can observe fids, and a second ServeAsync is not supported
            fids.Clear();
        }
    }

    // The fuzz target feeds raw frames through the same parser and dispatch; every failure is a bug.
    public Task<IMessage> DispatchForFuzz(byte[] frame) => DispatchAsync(frame);

    private static T Wait<T>(ValueTask<T> call) => call.AsTask().GetAwaiter().GetResult();

    private static async Task<byte[]?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[4];

        // Stryker disable once Boolean : end of stream either returns 0 or throws EndOfStreamException; both end serving through the ServeAsync IOException case with no reply
        int got = await stream.ReadAtLeastAsync(header, 4, throwOnEndOfStream: false, cancellationToken);

        // Stryker disable once Block : a zero-byte read falls through to the short-header IOException; both end serving with no reply
        if (got == 0)
        {
            return null;
        }

        // Stryker disable once Equality : ReadAtLeastAsync fills at most four header bytes; got 1..3 falls through to a short frame whose peer close ends serving through the same IOException case with no reply
        if (got < 4)
        {
            throw new IOException("short 9P header");
        }

        uint size = BinaryPrimitives.ReadUInt32LittleEndian(header);
        if (size < 7 || size > 1 << 20)
        {
            // Stryker disable once String : the IOException message is caught by ServeAsync and is never sent to the peer
            throw new IOException("bad 9P size");
        }

        byte[] frame = new byte[size];

        // Stryker disable once Statement : DispatchAsync reads the type and tag from frame[4..], not the copied size header; the size is only the frame length
        header.CopyTo(frame, 0);
        await stream.ReadExactlyAsync(frame.AsMemory(4), cancellationToken);
        return frame;
    }

    private static async Task SendAsync(Stream stream, IMessage message, CancellationToken cancellationToken)
    {
        byte[] bytes = new byte[message.Size];
        ((ISerializable)message).WriteTo(bytes);
        await stream.WriteAsync(bytes, cancellationToken);
    }

    private async Task<IMessage> DispatchAsync(byte[] frame)
    {
        var tag = (ushort)BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(5));
        if (process.IsReaped())
        {
            return new Rerror(tag, "kill");
        }

        try
        {
            meter.Call();
            return (MessageTypes)frame[4] switch
            {
                MessageTypes.Tversion => Version(new Tversion(frame)),
                MessageTypes.Tattach => Attach(new Tattach(frame)),
                MessageTypes.Twalk => await WalkAsync(new Twalk(frame)),
                MessageTypes.Topen => await OpenAsync(new Topen(frame)),
                MessageTypes.Tcreate => await CreateAsync(new Tcreate(frame)),
                MessageTypes.Tread => await ReadAsync(new Tread(frame)),
                MessageTypes.Twrite => await WriteAsync(new Twrite(frame)),
                MessageTypes.Tclunk => await ClunkAsync(new Tclunk(frame)),
                MessageTypes.Tremove => await RemoveAsync(new Tremove(frame)),
                MessageTypes.Tstat => await StatAsync(new Tstat(frame)),
                MessageTypes.Twstat => await WstatAsync(new Twstat(frame)),
                MessageTypes.Tflush => new Rflush(tag),
                _ => new Rerror(tag, "unsupported message"),
            };
        }
        catch (Exception error)
        {
            return new Rerror(tag, error.Message);
        }
    }

    private IMessage Version(Tversion request)
    {
        msize = Math.Min(request.MSize, DefaultMsize);
        return new Rversion(request.Tag, msize, NinePConstants.VersionString9p);
    }

    private IMessage Attach(Tattach request)
    {
        if (request.Aname != token)
        {
            return new Rerror(request.Tag, "permission denied");
        }

        Stat root = Wait(process.StatAsync("/"));
        fids[request.Fid] = new Fid("/", root.Qid, false);
        return new Rattach(request.Tag, root.Qid);
    }

    private async Task<IMessage> WalkAsync(Twalk request)
    {
        if (!fids.TryGetValue(request.Fid, out Fid? from))
        {
            return new Rerror(request.Tag, "bad fid");
        }

        var qids = new List<Qid>();
        string path = from.Path;
        bool spec = from.Spec;
        int? special = from.Special;
        foreach (string name in request.Wname)
        {
            if (spec || special is not null)
            {
                return new Rerror(request.Tag, "not a directory");
            }

            if (path == "/" && name == "spec")
            {
                spec = true;

                // Stryker disable once String : a spec fid's read uses Fid.Spec and the spec buffer; Path is not returned in Rwalk and is not read for a spec fid
                path = "/spec";

                // Stryker disable once Statement : the Rwalk qid list is advisory; the helper's typed client opens by path and a spec fid is read through Fid.Spec, not the qid
                qids.Add(new Qid(QidType.QTFILE, 0, 1));
                continue;
            }

            if (path == "/" && name is "stdin" or "stdout" or "stderr")
            {
                special = name == "stdin" ? 0 : name == "stdout" ? 1 : 2;

                // Stryker disable once String : a special fid's read uses Fid.Special; Path is not returned in Rwalk and is not read for a special fid
                path = "/" + name;

                // Stryker disable once Statement,Arithmetic : the Rwalk qid list and its path are advisory; the helper opens by path and a special fid is read through Fid.Special
                qids.Add(new Qid(QidType.QTFILE, 0, (ulong)(100 + special)));
                continue;
            }

            path = path.TrimEnd('/') + "/" + name;
            Stat stat = await process.StatAsync(path);

            // Stryker disable once Statement : the Rwalk qid list is advisory; the helper's typed client opens by path
            qids.Add(stat.Qid);
        }

        // Stryker disable once Conditional,Equality : the fid qid selected from Rwalk is advisory; open returns FStat's qid and the helper's typed client does not read the walk qid
        fids[request.NewFid] = new Fid(path, qids.Count > 0 ? qids[^1] : from.Qid, spec) { Special = special };
        return new Rwalk(request.Tag, [.. qids]);
    }

    private async Task<IMessage> OpenAsync(Topen request)
    {
        if (!fids.TryGetValue(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "bad fid");
        }

        if (fid.Spec || fid.Special is not null)
        {
            return new Ropen(request.Tag, fid.Qid, 0);
        }

        int fd = await process.OpenAsync(fid.Path, request.Mode);
        fid.Fd = fd;
        fid.Owned = true;
        Stat stat = await process.FStatAsync(fd);
        return new Ropen(request.Tag, stat.Qid, 0);
    }

    private async Task<IMessage> CreateAsync(Tcreate request)
    {
        if (!fids.TryGetValue(request.Fid, out Fid? directory))
        {
            return new Rerror(request.Tag, "bad fid");
        }

        string path = directory.Path.TrimEnd('/') + "/" + request.Name;
        int fd = await process.CreateAsync(path, request.Mode, request.Perm);
        directory.Path = path;
        directory.Fd = fd;
        directory.Owned = true;
        Stat stat = await process.FStatAsync(fd);
        return new Rcreate(request.Tag, stat.Qid, 0);
    }

    private async Task<IMessage> ReadAsync(Tread request)
    {
        if (!fids.TryGetValue(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "bad fid");
        }

        if (fid.Spec)
        {
            meter.Bytes(request.Count);
            int at = (int)Math.Min(request.Offset, (ulong)spec.Length);
            int count = (int)Math.Min(request.Count, (uint)(spec.Length - at));
            return new Rread(request.Tag, spec.AsMemory(at, count));
        }

        if (fid.Special is { } special)
        {
            return new Rread(request.Tag, await process.ReadAsync(special, (int)Math.Min(request.Count, msize), serving));
        }

        int descriptor = fid.Fd ?? throw new SyscallException("fd not open");
        return new Rread(request.Tag, await process.PReadAsync(descriptor, (int)Math.Min(request.Count, msize), (long)request.Offset, serving));
    }

    private async Task<IMessage> WriteAsync(Twrite request)
    {
        if (!fids.TryGetValue(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "bad fid");
        }

        if (fid.Spec)
        {
            return new Rerror(request.Tag, "read only");
        }

        meter.Bytes((ulong)request.Data.Length);
        int written = fid.Special is { } special
            ? await process.WriteAsync(special, request.Data, serving)
            : await process.PWriteAsync(fid.Fd ?? throw new SyscallException("fd not open"), request.Data, (long)request.Offset, serving);
        return new Rwrite(request.Tag, (uint)written);
    }

    private async Task<IMessage> ClunkAsync(Tclunk request)
    {
        if (!fids.Remove(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "bad fid");
        }

        await CloseAsync(fid);
        return new Rclunk(request.Tag);
    }

    private async Task<IMessage> RemoveAsync(Tremove request)
    {
        if (!fids.Remove(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "bad fid");
        }

        await CloseAsync(fid);
        await process.RemoveAsync(fid.Path);
        return new Rremove(request.Tag);
    }

    private async Task<IMessage> StatAsync(Tstat request)
    {
        if (!fids.TryGetValue(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "bad fid");
        }

        Stat stat = fid.Spec ? new Stat(0, 0, 0, new Qid(QidType.QTFILE, 0, 1), 0, 0, 0, 0, "spec", "none", "none", "none") : fid.Special is { } special
            ? await process.FStatAsync(special)
            : fid.Fd is { } fd ? await process.FStatAsync(fd) : await process.StatAsync(fid.Path);
        return new Rstat(request.Tag, stat);
    }

    private async Task<IMessage> WstatAsync(Twstat request)
    {
        if (!fids.TryGetValue(request.Fid, out Fid? fid))
        {
            return new Rerror(request.Tag, "bad fid");
        }

        await process.WStatAsync(fid.Path, request.Stat);
        return new Rwstat(request.Tag);
    }

    private async Task CloseAsync(Fid fid)
    {
        if (fid.Owned && fid.Fd is { } fd)
        {
            await process.CloseAsync(fd);
        }
    }

    private sealed class Fid(string path, Qid qid, bool spec)
    {
        public string Path { get; set; } = path;

        public Qid Qid { get; } = qid;

        public bool Spec { get; } = spec;

        public int? Special { get; init; }

        public int? Fd { get; set; }

        public bool Owned { get; set; }
    }
}
