using System.Buffers.Binary;
using System.Text;
using System.Threading.Channels;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Commands;

// aan(8), as 9front's aan.c: a reliable tunnel over a connection that may break.  Each side
// numbers its messages and acknowledges the other's; on a reconnect the unacknowledged
// messages are sent again, so a client that roams keeps its stream.  The client dials, the
// server accepts on an already announced network directory, and both carry stdin and stdout.
public static class Aan
{
    private const int BufSize = 8 * 1024;
    private const int HeaderSize = 12;
    private const int MaxTo = 24 * 3600;
    private const uint NoMessage = uint.MaxValue;

    private const string Usage = "usage: aan [-cd] [-m maxto] dialstring|netdir\n";

    public static async Task MainAsync(Process process, IReadOnlyList<string> argv)
    {
        Options options = Parse(argv);
        if (options.Usage)
        {
            await UsageAsync(process);
        }

        var tunnel = new Tunnel(process, options.Address, options.Client, options.MaxTo, options.Debug);
        await tunnel.RunAsync();
        process.Exits(null);
    }

    // ARGBEGIN's flags: -c, -d and -m maxto, and exactly one dialstring or netdir.
    internal static Options Parse(IReadOnlyList<string> argv)
    {
        var arguments = new Arguments(argv);
        bool client = false, debug = false, usage = false;
        int maxto = MaxTo;
        foreach (char c in arguments.Flags())
        {
            switch (c)
            {
                case 'c':
                    client = true;
                    break;
                case 'd':
                    debug = true;
                    break;
                case 'm':
                    string? value = arguments.Value();
                    if (value is null)
                    {
                        usage = true;
                    }
                    else
                    {
                        _ = int.TryParse(value, out maxto);
                    }

                    break;
                default:
                    usage = true;
                    break;
            }
        }

        IReadOnlyList<string> rest = arguments.Rest();
        return new Options(client, debug, maxto, rest.Count == 1 ? rest[0] : string.Empty, usage || rest.Count != 1);
    }

    private static async Task<string> UsageAsync(Process process)
    {
        try
        {
            await process.WriteAsync(2, Encoding.UTF8.GetBytes(Usage));
        }
        catch (SyscallException)
        {
        }

        process.Exits("usage");
        return default!;
    }

    internal readonly record struct Options(bool Client, bool Debug, int MaxTo, string Address, bool Usage);

    private sealed class Tunnel
    {
        private readonly Process process;
        private readonly string address;
        private readonly bool client;
        private readonly int maxto;
        private readonly bool debug;
        private readonly SemaphoreSlim sending = new(1, 1);
        private readonly object gate = new();
        private readonly Queue<Buf> unacked = [];
        private readonly Channel<Buf> unsent = Channel.CreateBounded<Buf>(10);
        private readonly Channel<Buf> empty = Channel.CreateBounded<Buf>(10);
        private int netfd = -1;
        private int generation;
        private uint inmsg;
        private uint outmsg;
        private uint lastacked;
        private bool done;
        private bool failed;
        private int lostsync;
        private CancellationTokenSource connection = new();

        public Tunnel(Process process, string address, bool client, int maxto, bool debug)
        {
            this.process = process;
            this.address = address;
            this.client = client;
            this.maxto = maxto;
            this.debug = debug;
            for (int i = 0; i < 10; i++)
            {
                empty.Writer.TryWrite(new Buf());
            }
        }

        public async Task RunAsync()
        {
            netfd = await ConnectAsync(maxto);
            _ = Task.Run(FromClientAsync);
            _ = Task.Run(() => FromNetAsync(connection.Token));
            _ = Task.Run(TimerAsync);

            while (!done)
            {
                if (failed || netfd < 0)
                {
                    await ReconnectAsync();
                    continue;
                }

                Task<bool> reads = unsent.Reader.WaitToReadAsync().AsTask();
                Task delay = Task.Delay(1000);
                if (await Task.WhenAny(reads, delay) == delay)
                {
                    continue;
                }

                if (!await reads)
                {
                    break;
                }

                Buf b = await unsent.Reader.ReadAsync();
                await SendAsync(b);
            }
        }

        private async Task FromClientAsync()
        {
            while (!done)
            {
                Buf b = await empty.Reader.ReadAsync();
                ReadOnlyMemory<byte> read = await process.ReadAsync(0, BufSize);
                b.Length = read.Length;
                read.CopyTo(b.Data);
                b.Message = outmsg++;
                await unsent.Writer.WriteAsync(b);
                if (b.Length == 0)
                {
                    return;
                }
            }
        }

        private async Task FromNetAsync(CancellationToken cancellationToken)
        {
            int myGeneration;
            lock (gate)
            {
                myGeneration = generation;
            }

            var header = new byte[HeaderSize];
            var data = new byte[BufSize];
            while (!done && !cancellationToken.IsCancellationRequested)
            {
                if (netfd < 0)
                {
                    await Task.Delay(10, cancellationToken);
                    continue;
                }

                if (!await ReadExactAsync(netfd, header, cancellationToken))
                {
                    await LostAsync(myGeneration);
                    return;
                }

                uint count = BinaryPrimitives.ReadUInt32LittleEndian(header);
                uint message = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4));
                uint acked = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8));
                lock (gate)
                {
                    lostsync = 0;
                }

                if (count == 0)
                {
                    if (message == NoMessage)
                    {
                        continue;
                    }

                    done = true;
                    return;
                }

                if (count > BufSize ||
                    !await ReadExactAsync(netfd, data.AsMemory(0, (int)count), cancellationToken))
                {
                    await LostAsync(myGeneration);
                    return;
                }

                if (message != inmsg)
                {
                    continue;
                }

                inmsg++;
                await AckAsync(acked);
                try
                {
                    await process.WriteAsync(1, data.AsMemory(0, (int)count));
                }
                catch (SyscallException)
                {
                    done = true;
                    return;
                }
            }
        }

        private async Task TimerAsync()
        {
            while (!done)
            {
                await Task.Delay(4000);
                if (netfd < 0)
                {
                    continue;
                }

                var header = new byte[HeaderSize];
                BinaryPrimitives.WriteUInt32LittleEndian(header, 0);
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), NoMessage);
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), inmsg);
                if (!await SendRawAsync(header))
                {
                    failed = true;
                    continue;
                }

                lock (gate)
                {
                    if (++lostsync > 2)
                    {
                        failed = true;
                    }
                }
            }
        }

        private async Task SendAsync(Buf b)
        {
            lock (gate)
            {
                unacked.Enqueue(b);
            }

            if (netfd < 0)
            {
                return;
            }

            var header = new byte[HeaderSize];
            BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)b.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), b.Message);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), inmsg);
            if (!await SendRawAsync([.. header, .. b.Data.AsSpan(0, b.Length)]))
            {
                failed = true;
                return;
            }

            if (b.Length == 0)
            {
                done = true;
            }
        }

        private async Task AckAsync(uint acked)
        {
            while ((long)(acked - lastacked) > 0)
            {
                Buf? b;
                lock (gate)
                {
                    if (unacked.Count == 0)
                    {
                        break;
                    }

                    b = unacked.Dequeue();
                }

                b.Message = NoMessage;
                await empty.Writer.WriteAsync(b);
                lastacked++;
            }
        }

        private async Task ReconnectAsync()
        {
            await connection.CancelAsync();
            await CloseNetAsync();
            connection = new CancellationTokenSource();
            lock (gate)
            {
                generation++;
                lostsync = 0;
                failed = false;
            }

            netfd = await ConnectAsync(maxto);
            await SynchronizeAsync();
            _ = Task.Run(() => FromNetAsync(connection.Token));
        }

        private async Task SynchronizeAsync()
        {
            List<Buf> pending;
            lock (gate)
            {
                pending = [.. unacked];
            }

            foreach (Buf b in pending)
            {
                var header = new byte[HeaderSize];
                BinaryPrimitives.WriteUInt32LittleEndian(header, (uint)b.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), b.Message);
                BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), inmsg);
                if (!await SendRawAsync([.. header, .. b.Data.AsSpan(0, b.Length)]))
                {
                    failed = true;
                    return;
                }
            }
        }

        private async Task<int> ConnectAsync(int seconds)
        {
            if (client)
            {
                while (true)
                {
                    try
                    {
                        return await Net.DialAsync(process, address);
                    }
                    catch (SyscallException error)
                    {
                        if (error.Message.Contains("refused", StringComparison.Ordinal))
                        {
                            throw;
                        }

                        await Task.Delay(1000);
                    }
                }
            }

            (int ctl, string dir) = await Net.ListenAsync(process, address);
            _ = ctl;
            return await Net.AcceptAsync(process, ctl, dir);
        }

        private async Task LostAsync(int myGeneration)
        {
            bool current;
            lock (gate)
            {
                current = generation == myGeneration;
            }

            if (current)
            {
                await CloseNetAsync();
            }
        }

        private async Task CloseNetAsync()
        {
            int fd;
            lock (gate)
            {
                fd = netfd;
                netfd = -1;
            }

            if (fd >= 0)
            {
                try
                {
                    await process.CloseAsync(fd);
                }
                catch (SyscallException)
                {
                }
            }
        }

        private async Task<bool> SendRawAsync(byte[] bytes)
        {
            if (netfd < 0)
            {
                return false;
            }

            await sending.WaitAsync();
            try
            {
                int fd = netfd;
                int at = 0;
                while (at < bytes.Length)
                {
                    await process.WriteAsync(fd, bytes.AsMemory(at));
                    at += bytes.Length - at;
                }

                return true;
            }
            catch (SyscallException)
            {
                return false;
            }
            finally
            {
                sending.Release();
            }
        }

        private async Task<bool> ReadExactAsync(int fd, byte[] buffer, CancellationToken cancellationToken)
            => await ReadExactAsync(fd, buffer.AsMemory(), cancellationToken);

        private async Task<bool> ReadExactAsync(int fd, Memory<byte> buffer, CancellationToken cancellationToken)
        {
            int at = 0;
            while (at < buffer.Length)
            {
                ReadOnlyMemory<byte> read;
                try
                {
                    read = await process.ReadAsync(fd, buffer.Length - at, cancellationToken);
                }
                catch (SyscallException)
                {
                    return false;
                }

                if (read.IsEmpty)
                {
                    return false;
                }

                read.CopyTo(buffer[at..]);
                at += read.Length;
            }

            return true;
        }

        private sealed class Buf
        {
            public byte[] Data { get; } = new byte[BufSize];

            public int Length { get; set; }

            public uint Message { get; set; }
        }
    }
}
