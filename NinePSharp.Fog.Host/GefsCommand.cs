using System.Globalization;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Gefs;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Host;

// gefs, as 9front's gefs(4): a store kept in a file of the namespace, served by one process and
// the procs it starts, which alone read and write the file. -r reams the file and exits; without
// it the store is served on /srv/srv, its console on /srv/srv.cmd, on standard input and output
// with -s, and on each address given with -a, until the console's halt commits it and ends them.
// -A takes attaches without authentication. Fog's own: -z gives the size of a file -r makes,
// as 9front's gefs reams a device that is already there; the file is made exclusive and its
// owner's alone, so no other process can open it while the store is served.
public sealed class GefsCommand
{
    private const string Usage = "usage: gefs [-As] [-r user] [-z size] [-n srv] [-a net]... -f dev\n";
    private const uint Exclusive = 0x20000000;
    private const long DefaultSize = 1L << 30;
    private const int MaxAnnounce = 16;
    private const int BlockSize = 16384;

    private readonly Process process;
    private readonly List<string> announce = [];
    private readonly List<Process> procs = [];
    private readonly TaskCompletionSource halted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? owner;
    private bool noauth;
    private bool stdio;
    private string srvname = "gefs";

    private GefsCommand(Process process) => this.process = process;

    public static Task MainAsync(Process process, IReadOnlyList<string> argv) => new GefsCommand(process).RunAsync(argv);

    // A size as -m takes one: a number of bytes, or of KiB, MiB or GiB with k, m or g after it,
    // rounded down to whole blocks.
    internal static long? Size(string text)
    {
        int digits = 0;
        while (digits < text.Length && char.IsAsciiDigit(text[digits]))
        {
            digits++;
        }

        if (digits == 0 || !long.TryParse(text.AsSpan(0, digits), NumberStyles.None, CultureInfo.InvariantCulture, out long n))
        {
            return null;
        }

        int shift = text[digits..] switch
        {
            "" => 0,
            "k" or "K" => 10,
            "m" or "M" => 20,
            "g" or "G" => 30,
            _ => -1,
        };
        if (shift < 0 || n > long.MaxValue >> shift)
        {
            return null;
        }

        long size = (n << shift) / BlockSize * BlockSize;
        return size >= BlockSize * 64 ? size : null;
    }

    // A console command's answer: help, snap, sync and halt, as gefs's cmdtab takes them.
    private static string Console(GefsServer server, string line, out bool halt)
    {
        halt = false;
        List<string> f = Process.Tokenize(line, 4);
        if (f.Count == 0 || f[0].Length == 0)
        {
            return string.Empty;
        }

        string[] ap = [.. f.Skip(1)];
        switch (f[0])
        {
            case "help" when ap.Length == 0:
                return "help -- show this help\n"
                    + "halt -- stop all writers, sync, and go read-only\n"
                    + "snap -[mdl] [old [new]] -- manage snapshots\n"
                    + "sync -- flush all pending writes to disk\n";
            case "sync" when ap.Length == 0:
                return Sync(server) ?? "synced\n";
            case "halt" when ap.Length == 0:
                halt = true;
                return "gefs: ending...\n";
            case "snap" when ap.Length is >= 1 and <= 3:
                return Snap(server, ap);
            default:
                return $"unknown command '{string.Join(' ', f)}'\n";
        }
    }

    // snapfs: -l lists, -d deletes old, and otherwise new is a snapshot of old, -m a mutable one.
    private static string Snap(GefsServer server, string[] ap)
    {
        bool mutable = false, delete = false;
        int i = 0;
        for (; i < ap.Length && ap[i].StartsWith('-'); i++)
        {
            foreach (char c in ap[i][1..])
            {
                switch (c)
                {
                    case 'm':
                        mutable = true;
                        break;
                    case 'd':
                        delete = true;
                        break;
                    case 'l':
                        return string.Concat(server.Labels().Select(l => $"snap {l.Name}{(l.Mutable ? " [mutable]" : string.Empty)}\n"));
                    default:
                        return "usage: snap -[Smdl] [old [new]]\n";
                }
            }
        }

        string[] names = ap[i..];
        if (delete ? names.Length != 1 : names.Length != 2)
        {
            return "usage: snap -[md] old [new]\n";
        }

        if (Sync(server) is { } failed)
        {
            return failed;
        }

        string old = names[0];
        if (!server.Labels().Any(l => l.Name == old))
        {
            return $"snap: open '{old}': does not exist\n";
        }

        try
        {
            if (delete)
            {
                server.Delete(old);
                return $"deleted: {old}\n";
            }

            if (server.Labels().Any(l => l.Name == names[1]))
            {
                return $"snap: already exists '{names[1]}'\n";
            }

            server.Snap(old, names[1], mutable);
            return mutable ? $"forked: {names[1]} from {old}\n" : $"labeled: {names[1]} from {old}\n";
        }
        catch (GefsException error) when (error.Message == "snap -- is currently mounted")
        {
            return $"snap: snap is mounted: '{old}'\n";
        }
        catch (GefsException error)
        {
            return $"snap: {error.Message}\n";
        }
    }

    private static string? Sync(GefsServer server)
    {
        try
        {
            server.Sync();
            return null;
        }
        catch (Exception error) when (error is GefsException or IOException)
        {
            return $"sync error: {error.Message}\n";
        }
    }

    // readn: n bytes, or fewer at the end.
    private static async Task<byte[]> ReadnAsync(Process p, int fd, int n)
    {
        var all = new List<byte>();
        for (ReadOnlyMemory<byte> more; all.Count < n && !(more = await p.ReadAsync(fd, n - all.Count)).IsEmpty;)
        {
            all.AddRange(more.Span);
        }

        return [.. all];
    }

    private static async Task WriteAsync(Process p, int fd, byte[] reply)
    {
        try
        {
            await p.WriteAsync(fd, reply);
        }
        catch (SyscallException error)
        {
            throw new IOException(error.Message);
        }
    }

    private async Task RunAsync(IReadOnlyList<string> argv)
    {
        string? dev = null, reamuser = null;
        long size = DefaultSize;
        var arguments = new Arguments(argv);
        foreach (char c in arguments.Flags())
        {
            switch (c)
            {
                case 'A':
                    noauth = true;
                    break;
                case 's':
                    stdio = true;
                    break;
                case 'r':
                    reamuser = await arguments.EargfAsync(UsageAsync);
                    break;
                case 'z':
                    size = Size(await arguments.EargfAsync(UsageAsync)) ?? await FatalAsync<long>("bad size");
                    break;
                case 'n':
                    srvname = await arguments.EargfAsync(UsageAsync);
                    break;
                case 'a':
                    if (announce.Count == MaxAnnounce)
                    {
                        await FatalAsync<int>("too many announces");
                    }

                    announce.Add(await arguments.EargfAsync(UsageAsync));
                    break;
                case 'f':
                    dev = await arguments.EargfAsync(UsageAsync);
                    break;
                default:
                    await UsageAsync();
                    break;
            }
        }

        if (dev is null || arguments.Rest().Count != 0)
        {
            await UsageAsync();
            return;
        }

        if (reamuser is not null)
        {
            await ReamAsync(dev, reamuser, size);
        }
        else
        {
            await ServeAsync(dev);
        }

        process.Exits(null);
    }

    // reamfs: the file made if it is not there, and a new store written on it.
    private async Task ReamAsync(string dev, string user, long size)
    {
        int fd;
        try
        {
            fd = await process.OpenAsync(dev, NinePConstants.ORDWR);
        }
        catch (SyscallException)
        {
            fd = await Fatal(() => process.CreateAsync(dev, NinePConstants.ORDWR, Exclusive | 0b110_000_000), $"create {dev}");
            NinePSharp.Messages.Stat d = Process.NullDir;
            await Fatal(() => process.FWStatAsync(fd, new NinePSharp.Messages.Stat(0, d.Type, d.Dev, d.Qid, d.Mode, d.Atime, d.Mtime, (ulong)size, d.Name, d.Uid, d.Gid, d.Muid)), $"size {dev}");
        }

        try
        {
            KernelDevice device = await DeviceAsync(fd, dev);
            try
            {
                using GefsServer server = GefsServer.Ream(device, user, (u, g) => u == g, TimeProvider.System);
            }
            catch (GefsException error)
            {
                await FatalAsync<int>($"ream {dev}: {error.Message}");
            }
        }
        finally
        {
            await process.CloseAsync(fd);
        }
    }

    // The posts made, and the server's process started: it loads the store, on its own copy of
    // the file's descriptor, as it alone reads and writes it once the command has returned.
    private async Task ServeAsync(string dev)
    {
        int fd = await Fatal(() => process.OpenAsync(dev, NinePConstants.ORDWR), $"open {dev}");
        long length = await LengthAsync(fd, dev);
        var posted = new List<int>();
        int srvfd = await PostfdAsync(srvname, string.Empty, 0b110_110_110, posted);
        int ctlfd = await PostfdAsync(srvname, ".cmd", 0b110_000_000, posted);
        var loaded = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        process.Fork(RforkFlags.Proc | RforkFlags.Fdg | RforkFlags.Noteg | RforkFlags.Nowait, gefs => RunfsAsync(gefs, new KernelDevice(gefs, fd, length), fd, srvfd, ctlfd, posted, loaded));
        foreach (int f in posted.Append(srvfd).Append(ctlfd).Append(fd))
        {
            await process.CloseAsync(f);
        }

        if (await loaded.Task is { } failed)
        {
            await FatalAsync<int>($"load {dev}: {failed}");
        }
    }

    // The server's process: the procs serving the posts, the console and the announces, until halt.
    private async Task RunfsAsync(Process gefs, KernelDevice device, int devfd, int srvfd, int ctlfd, List<int> posted, TaskCompletionSource<string?> loaded)
    {
        device.Gone = () => halted.TrySetResult();
        GefsServer server;
        try
        {
            server = GefsServer.Load(device, InGroup, TimeProvider.System);
            GefsFs main = server.Mount("main", "none");
            owner = main.Owner;
            server.Release(main);
        }
        catch (GefsException error)
        {
            loaded.SetResult(error.Message);
            return;
        }

        loaded.SetResult(null);
        try
        {
            Launch(gefs, p => ConnAsync(p, server, srvfd, srvfd));
            Launch(gefs, p => ConsAsync(p, server, ctlfd));
            Launch(gefs, p => SnapAsync(p, server));
            if (stdio)
            {
                Launch(gefs, p => ConnAsync(p, server, 0, 1));
            }

            foreach (string addr in announce)
            {
                Launch(gefs, p => AnnounceAsync(p, server, addr));
            }

            // Waiting in a sleep, which a note ends, so the process is killed as any other is.
            Task sleep = gefs.SleepAsync(int.MaxValue).AsTask();
            await Task.WhenAny(halted.Task, sleep);
            if (sleep.IsCompleted)
            {
                await sleep;
            }
        }
        finally
        {
            try
            {
                server.Dispose();
            }
            catch (Exception error) when (error is GefsException or IOException)
            {
                // The device is gone with the process, and what was not committed with it.
            }

            lock (procs)
            {
                foreach (Process p in procs)
                {
                    p.Kill();
                }
            }

            foreach (int f in posted.Append(devfd).Append(srvfd).Append(ctlfd))
            {
                try
                {
                    await gefs.CloseAsync(f);
                }
                catch (Exception)
                {
                    // Closed already, or the process is gone and its descriptors with it.
                }
            }
        }
    }

    private void Launch(Process parent, Func<Process, Task> body, RforkFlags flags = RforkFlags.Fdg)
        => parent.Fork(RforkFlags.Proc | RforkFlags.Nowait | flags, async p =>
        {
            lock (procs)
            {
                procs.Add(p);
            }

            await body(p);
        });

    // The snapshots as files, posted on /srv/srv.snap, its owner's alone as the console is; the
    // procs serving them are the server's, ended with the rest.
    private async Task SnapAsync(Process p, GefsServer server)
    {
        Srv.Enter(p);
        var files = new SnapFiles(server, () => owner ?? "none");
        files.Srv.Forker = (fn, flags) =>
        {
            Launch(
                Srv.Up,
                async c =>
                {
                    Srv.Enter(c);
                    await fn();
                },
                RforkFlags.Mem | flags);
            return Task.CompletedTask;
        };
        int fd = await files.Srv.PostAsync($"{srvname}.snap");
        if (fd < 0)
        {
            await p.WriteAsync(2, Encoding.UTF8.GetBytes($"gefs: post {srvname}.snap: {files.Srv.Errstr}\n"));
            return;
        }

        await p.CloseAsync(fd);
    }

    // runfs: one connection's messages, until the client hangs up.
    private Task ConnAsync(Process p, GefsServer server, int rfd, int wfd)
        => new GefsConn(server, n => ReadnAsync(p, rfd, n), reply => WriteAsync(p, wfd, reply), () => FactotumAuth.NewAsync(p), noauth).ServeAsync();

    // runannounce: each call taken on the address served as a connection of its own.
    private async Task AnnounceAsync(Process p, GefsServer server, string addr)
    {
        (int actl, string adir) = await Fatal(() => Net.AnnounceAsync(p, addr), $"announce {addr}");
        while (true)
        {
            (int lctl, string ldir) = await Fatal(() => Net.ListenAsync(p, adir), $"listen {addr}");
            int fd;
            try
            {
                fd = await Net.AcceptAsync(p, lctl, ldir);
            }
            catch (SyscallException)
            {
                await p.CloseAsync(lctl);
                continue;
            }

            await p.CloseAsync(lctl);
            Launch(p, c => ConnAsync(c, server, fd, fd));
            await p.CloseAsync(fd);
            GC.KeepAlive(actl);
        }
    }

    // runcons: a command a line, its answer and the prompt written back, as gefs's console.
    private async Task ConsAsync(Process p, GefsServer server, int fd)
    {
        while (true)
        {
            await p.WriteAsync(fd, "gefs# "u8.ToArray());
            ReadOnlyMemory<byte> line = await p.ReadAsync(fd, 255);
            if (line.IsEmpty)
            {
                return;
            }

            string answer = Console(server, Encoding.UTF8.GetString(line.Span), out bool halt);
            if (answer.Length != 0)
            {
                await p.WriteAsync(fd, Encoding.UTF8.GetBytes(answer));
            }

            if (halt)
            {
                halted.TrySetResult();
                return;
            }
        }
    }

    // ingroup without a user table: each user alone in its own group, and the owner of main's
    // root in adm too.
    private bool InGroup(string user, string group) => user == group || (group == "adm" && user == owner);

    // postfd: /srv/name followed by suff, holding one end of a pipe, removed when the server's
    // process lets the file go; the other end is the server's.
    private async Task<int> PostfdAsync(string name, string suff, uint mode, List<int> posted)
    {
        (int fd0, int fd1) = await process.PipeAsync();
        int cfd = await Fatal(() => process.CreateAsync($"/srv/{name}{suff}", NinePConstants.OWRITE | NinePConstants.ORCLOSE, mode), $"create /srv/{name}{suff}");
        posted.Add(cfd);
        await process.WriteAsync(cfd, Encoding.UTF8.GetBytes(fd0.ToString(CultureInfo.InvariantCulture)));
        await process.CloseAsync(fd0);
        return fd1;
    }

    private async Task<KernelDevice> DeviceAsync(int fd, string dev) => new(process, fd, await LengthAsync(fd, dev));

    private async Task<long> LengthAsync(int fd, string dev)
    {
        long length = (long)(await process.FStatAsync(fd)).Length;
        if (length % BlockSize != 0)
        {
            await process.CloseAsync(fd);
            await FatalAsync<int>($"{dev}: device size is not a whole number of blocks");
        }

        return length;
    }

    private async Task<T> Fatal<T>(Func<ValueTask<T>> call, string what)
    {
        try
        {
            return await call();
        }
        catch (SyscallException error)
        {
            return await FatalAsync<T>($"{what}: {error.Message}");
        }
    }

    private async Task<T> Fatal<T>(Func<Task<T>> call, string what)
    {
        try
        {
            return await call();
        }
        catch (SyscallException error)
        {
            return await FatalAsync<T>($"{what}: {error.Message}");
        }
    }

    private async Task Fatal(Func<ValueTask> call, string what)
    {
        try
        {
            await call();
        }
        catch (SyscallException error)
        {
            await FatalAsync<int>($"{what}: {error.Message}");
        }
    }

    // sysfatal: the message on standard error, and the process ended with it.
    private async Task<T> FatalAsync<T>(string message)
    {
        await process.WriteAsync(2, Encoding.UTF8.GetBytes($"gefs: {message}\n"));
        process.Exits(message);
        return default!;
    }

    private async Task<string> UsageAsync()
    {
        await process.WriteAsync(2, Encoding.UTF8.GetBytes(Usage));
        process.Exits("usage");
        return string.Empty;
    }
}
