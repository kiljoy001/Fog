using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NinePSharp.Constants;
using NinePSharp.Messages;
using NinePSharp.Parser;
using NinePSharp.Server;
using NinePSharp.Server.FileSystem;
using NinePSharp.Server.Identity;

namespace NinePSharp.Fog.Client;

// The tree fog serves on the conversation, as rcpu's client serves its namespace with exportfs:
// the terminal at /dev/cons and its control at /dev/consctl, the standard streams at /fd/10, 11
// and 12, interrupts at /mnt/cpunote/data, rc's status at /env/rstatus, and at /root the session's
// fork of the scratch store, never the machine's own files.
internal sealed class Export : INinePFSDispatcher, INinePSessionLifecycle
{
    private const uint ReadWrite = 0b110_110_110;

    private readonly NinePFSDispatcher server;
    private readonly Fixed rstatus = new("rstatus") { Mode = ReadWrite };
    private readonly Local local;
    private readonly Fork fork;
    private readonly Device consctl;

    // The fids consctl is open on, by session.
    private readonly HashSet<(string Session, uint Fid)> consctls = [];

    public Export(Local local, Fork fork, CancellationToken hangup)
    {
        this.local = local;
        this.fork = fork;

        // Stryker disable once String : the root's own name is never served; a walk starts at it
        var root = new FixedDir("/");
        var dev = new FixedDir("dev");
        dev.AddChild(new Device("cons", ct => Read(local.ReadConsole, ct), local.WriteConsole, hangup));
        consctl = new Device("consctl", null, (data, _) => Consctl(data.Span), hangup);
        dev.AddChild(consctl);
        root.AddChild(dev);
        var fd = new FixedDir("fd");
        fd.AddChild(new Device("10", async ct => await ReadAsync(local.Input, ct), null, hangup));
        fd.AddChild(new Device("11", null, (data, ct) => WriteAsync(local.Output, data, ct), hangup));
        fd.AddChild(new Device("12", null, (data, ct) => WriteAsync(local.Error, data, ct), hangup));
        root.AddChild(fd);
        var cpunote = new FixedDir("cpunote");
        cpunote.AddChild(new Device("data", async ct => Encoding.UTF8.GetBytes(await local.Interrupts.ReadAsync(ct)), null, hangup));
        var mnt = new FixedDir("mnt");
        mnt.AddChild(cpunote);
        root.AddChild(mnt);
        var env = new FixedDir("env", "rfailed");
        env.AddChild(rstatus);

        // Stryker disable once String,Initializer : the server function only removes rfailed; what it holds, and its mode, are never read
        env.AddChild(new Fixed("rfailed", "lost connection"u8.ToArray()) { Mode = ReadWrite });
        root.AddChild(env);
        root.AddChild(fork.Root("root"));
        server = new NinePFSDispatcher(NullLogger<NinePFSDispatcher>.Instance, new FileSystemBackend(root));
    }

    public string Status => Encoding.UTF8.GetString(rstatus.ReadAsync(0, (uint)rstatus.Length, CancellationToken.None).Result);

    // Each message served, consctl's opens and clunks counted as kbdfs counts them.
    public async Task<object> DispatchAsync(string sessionId, NinePMessage message, NinePDialect dialect, X509Certificate2? certificate = null)
    {
        object reply = await server.DispatchAsync(sessionId, message, dialect, certificate);
        if (message is NinePMessage.MsgTopen open && reply is Ropen opened)
        {
            // The tree's own opens ignore OTRUNC; a fork's file is emptied as gefs's open empties
            // it, and the fork leaves any other file as it is. consctl is counted however it is
            // opened, as rc's > opens it with OTRUNC.
            if ((open.Item.Mode & NinePConstants.OTRUNC) != 0)
            {
                await fork.TruncateAsync(opened.Qid.Path, CancellationToken.None);
            }

            if (opened.Qid.Path == consctl.GetStat(dialect).Qid.Path)
            {
                lock (consctls)
                {
                    consctls.Add((sessionId, open.Item.Fid));
                }
            }
        }
        else if (message is NinePMessage.MsgTclunk clunk)
        {
            Closed(f => f == (sessionId, clunk.Item.Fid));
        }

        return reply;
    }

    public async Task CloseSessionAsync(string sessionId)
    {
        await server.CloseSessionAsync(sessionId);
        Closed(f => f.Session == sessionId);
    }

    private static async Task<byte[]> Read(Func<CancellationToken, ValueTask<string?>> read, CancellationToken ct)
        => Encoding.UTF8.GetBytes(await read(ct) ?? string.Empty);

    private static async Task<byte[]> ReadAsync(Stream stream, CancellationToken ct)
    {
        byte[] buffer = new byte[8192];
        int n = await stream.ReadAsync(buffer, ct);
        return buffer[..n];
    }

    private static async ValueTask WriteAsync(Stream stream, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        await stream.WriteAsync(data, ct);

        // Stryker disable once Statement : the console's streams are unbuffered, so the flush has nothing to send
        await stream.FlushAsync(ct);
    }

    // kbdfs's consctl: rawon makes the terminal raw and rawoff cooked again, each read from the
    // start of the write.
    private ValueTask Consctl(ReadOnlySpan<byte> p)
    {
        if (p.StartsWith("rawon"u8))
        {
            local.Raw(true);
        }
        else if (p.StartsWith("rawoff"u8))
        {
            local.Raw(false);
        }
        else
        {
            throw new ArgumentException("invalid argument");
        }

        return ValueTask.CompletedTask;
    }

    // The terminal is cooked again once the last fid consctl is open on is clunked.
    private void Closed(Predicate<(string Session, uint Fid)> which)
    {
        bool cooked;
        lock (consctls)
        {
            cooked = consctls.RemoveWhere(which) > 0 && consctls.Count == 0;
        }

        if (cooked)
        {
            local.Raw(false);
        }
    }

    // A file whose reads and writes are the machine's, each read the next of what it gives, and
    // which ends with the conversation.
    // A directory of the export's own: nothing is made, linked or renamed in it, and of its files only
    // those named go, as rcpu's server function removes rfailed. The host is not trusted with the
    // export any more than with the machine: what it makes would be held in fog's memory.
    private sealed class FixedDir(string name, params string[] removable) : NinePDir(name)
    {
        public override Task<INinePNode> CreateAsync(string name, uint perm, byte mode, CancellationToken ct) => throw new NotSupportedException("permission denied");

        public override Task RemoveAsync(string name, CancellationToken ct)
            => removable.Contains(name, StringComparer.Ordinal) ? base.RemoveAsync(name, ct) : throw new NotSupportedException("permission denied");

        public override Task SymlinkAsync(string name, string target, CancellationToken ct) => throw new NotSupportedException("permission denied");

        public override Task LinkAsync(string name, INinePNode target, CancellationToken ct) => throw new NotSupportedException("permission denied");

        public override Task WstatAsync(Stat stat, CancellationToken ct) => throw new NotSupportedException("permission denied");
    }

    // A file of the export's own, rstatus and rfailed: no more than a status's worth is written to
    // it, and it is not renamed.
    private sealed class Fixed : NinePFile
    {
        private const int Limit = 8192;

        public Fixed(string name)
            : base(name)
        {
        }

        public Fixed(string name, byte[] content)
            : base(name, content)
        {
        }

        public override Task<uint> WriteAsync(ulong offset, byte[] data, CancellationToken ct)
            => offset > Limit || (ulong)data.Length > Limit - offset ? throw new NotSupportedException("file too large") : base.WriteAsync(offset, data, ct);

        public override Task WstatAsync(Stat stat, CancellationToken ct) => throw new NotSupportedException("permission denied");
    }

    private sealed class Device(
        string name,
        Func<CancellationToken, Task<byte[]>>? read,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask>? write,
        CancellationToken hangup) : NinePFile(name)
    {
        // What a read gave beyond the count it was asked for, which the next read gives first, as a
        // device keeps the rest of a line for the next read of it.
        private byte[] pending = [];

        public override Stat GetStat(NinePDialect dialect)
        {
            Mode = (read is null ? 0u : 0b100_100_100) | (write is null ? 0u : 0b010_010_010);
            return base.GetStat(dialect);
        }

        public override async Task<byte[]> ReadAsync(ulong offset, uint count, CancellationToken ct)
        {
            if (pending.Length == 0)
            {
                using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, hangup);

                // Stryker disable once NullCoalescing,String : a file with no reader has no read in its mode, so it is never opened to read
                pending = await (read ?? throw new NotSupportedException("permission denied"))(both.Token);
            }

            // Stryker disable once Equality : a slice of all of it is all of it
            byte[] data = pending.Length <= count ? pending : pending[..(int)count];
            pending = pending[data.Length..];
            return data;
        }

        public override async Task<uint> WriteAsync(ulong offset, byte[] data, CancellationToken ct)
        {
            // Stryker disable once NullCoalescing,String : a file with no writer has no write in its mode, so it is never opened to write
            await (write ?? throw new NotSupportedException("permission denied"))(data, ct);
            return (uint)data.Length;
        }

        public override Task WstatAsync(Stat stat, CancellationToken ct) => throw new NotSupportedException("permission denied");
    }
}
