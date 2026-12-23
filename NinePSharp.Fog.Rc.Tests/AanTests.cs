using System.Net;
using System.Net.Sockets;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Rc.Tests.Support;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// aan(8) client and server over a loopback call: what the client is given on its input
// comes out of the server's output, and the reverse.
public sealed class AanTests : IAsyncLifetime
{
    private FogKernel kernel = null!;
    private Process init = null!;

    public async Task InitializeAsync()
    {
        kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(Commands.Commands.All), "glenda");
        init = await kernel.BootAsync();
        for (int i = 0; i < 3; i++)
        {
            await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        }
    }

    public Task DisposeAsync()
    {
        foreach (Process process in kernel.Processes.Values)
        {
            process.Kill();
        }

        return Task.CompletedTask;
    }

    [Fact(Timeout = 30000)]
    public async Task ClientAndServerCarryBothDirections()
    {
        (int ctl, string dir) = await Net.AnnounceAsync(init, "tcp!127.0.0.1!0");
        string local = await ReadFileAsync(init, $"{dir}/local");
        string address = "tcp!" + local.Trim();

        (int serverInRead, int serverInWrite) = await init.PipeAsync();
        (int serverOutRead, int serverOutWrite) = await init.PipeAsync();
        (int clientInRead, int clientInWrite) = await init.PipeAsync();
        (int clientOutRead, int clientOutWrite) = await init.PipeAsync();

        init.Fork(
            RforkFlags.Proc | RforkFlags.Fdg,
            async child =>
            {
                await child.DupAsync(serverInRead, 0);
                await child.DupAsync(serverOutWrite, 1);
                await child.CloseAsync(serverInRead);
                await child.CloseAsync(serverOutWrite);
                await child.ExecAsync("/bin/aan", ["aan", dir]);
            });

        init.Fork(
            RforkFlags.Proc | RforkFlags.Fdg,
            async child =>
            {
                await child.DupAsync(clientInRead, 0);
                await child.DupAsync(clientOutWrite, 1);
                await child.CloseAsync(clientInRead);
                await child.CloseAsync(clientOutWrite);
                await child.ExecAsync("/bin/aan", ["aan", "-c", address]);
            });

        await init.CloseAsync(ctl);
        await init.WriteAsync(clientInWrite, "hello aan\n"u8.ToArray());
        Assert.Equal("hello aan\n", Encoding.UTF8.GetString((await init.ReadAsync(serverOutRead, 64)).Span));

        await init.WriteAsync(serverInWrite, "back\n"u8.ToArray());
        Assert.Equal("back\n", Encoding.UTF8.GetString((await init.ReadAsync(clientOutRead, 64)).Span));
    }

    [Fact(Timeout = 60000)]
    public async Task AReconnectResendsWithoutDuplicating()
    {
        (int ctl, string dir) = await Net.AnnounceAsync(init, "tcp!127.0.0.1!0");
        string local = await ReadFileAsync(init, $"{dir}/local");
        int port = int.Parse(local[(local.LastIndexOf('!') + 1)..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
        await using var proxy = new Proxy(port);

        (int serverInRead, int serverInWrite) = await init.PipeAsync();
        (int serverOutRead, int serverOutWrite) = await init.PipeAsync();
        (int clientInRead, int clientInWrite) = await init.PipeAsync();
        (int clientOutRead, int clientOutWrite) = await init.PipeAsync();

        init.Fork(
            RforkFlags.Proc | RforkFlags.Fdg,
            async child =>
            {
                await child.DupAsync(serverInRead, 0);
                await child.DupAsync(serverOutWrite, 1);
                await child.CloseAsync(serverInRead);
                await child.CloseAsync(serverOutWrite);
                await child.ExecAsync("/bin/aan", ["aan", dir]);
            });

        init.Fork(
            RforkFlags.Proc | RforkFlags.Fdg,
            async child =>
            {
                await child.DupAsync(clientInRead, 0);
                await child.DupAsync(clientOutWrite, 1);
                await child.CloseAsync(clientInRead);
                await child.CloseAsync(clientOutWrite);
                await child.ExecAsync("/bin/aan", ["aan", "-c", $"tcp!127.0.0.1!{proxy.Port}"]);
            });

        await init.CloseAsync(ctl);
        await init.WriteAsync(clientInWrite, "one\n"u8.ToArray());
        Assert.Equal("one\n", await ReadExactAsync(init, serverOutRead, 4));

        proxy.Drop();
        await Task.Delay(300);
        await init.WriteAsync(clientInWrite, "two\n"u8.ToArray());
        Assert.Equal("two\n", await ReadExactAsync(init, serverOutRead, 4));

        await init.WriteAsync(serverInWrite, "back\n"u8.ToArray());
        Assert.Equal("back\n", await ReadExactAsync(init, clientOutRead, 5));
    }

    [Fact(Timeout = 30000)]
    public async Task ClosingClientInputEndsTheClientAndServerNormally()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            (int inRead, int inWrite) = await init.PipeAsync();
            (int outRead, int outWrite) = await init.PipeAsync();
            (int errRead, int errWrite) = await init.PipeAsync();
            init.Fork(
                RforkFlags.Proc | RforkFlags.Fdg,
                async child =>
                {
                    await child.DupAsync(inRead, 0);
                    await child.DupAsync(outWrite, 1);
                    await child.DupAsync(errWrite, 2);
                    await child.CloseAsync(inRead);
                    await child.CloseAsync(inWrite);
                    await child.CloseAsync(outWrite);
                    await child.CloseAsync(errWrite);
                    await child.CloseAsync(outRead);
                    await child.CloseAsync(errRead);
                    await child.ExecAsync("/bin/aan", ["aan", "-c", $"tcp!127.0.0.1!{port}"]);
                });
            using TcpClient accepted = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(1200);
            await init.CloseAsync(inWrite);
            Waitmsg status = await init.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(string.Empty, status.Message);
            await init.CloseAsync(inRead);
            await init.CloseAsync(outWrite);
            await init.CloseAsync(errWrite);
            await init.CloseAsync(outRead);
            await init.CloseAsync(errRead);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void TheFlagsChooseTheSideTheDebugAndTheMaximumTimeout()
    {
        Aan.Options options = Aan.Parse(["aan", "-c", "-d", "-m", "10", "tcp!host!564"]);

        Assert.True(options.Client);
        Assert.True(options.Debug);
        Assert.Equal(10, options.MaxTo);
        Assert.Equal("tcp!host!564", options.Address);
        Assert.False(options.Usage);
    }

    [Fact]
    public void NoMaximumTimeoutKeepsTheDay()
    {
        Aan.Options options = Aan.Parse(["aan", "netdir"]);

        Assert.False(options.Client);
        Assert.False(options.Debug);
        Assert.Equal(24 * 3600, options.MaxTo);
        Assert.Equal("netdir", options.Address);
        Assert.False(options.Usage);
    }

    [Fact]
    public void ANonNumberMaximumTimeoutIsZeroAsAtoiGivesIt()
    {
        Aan.Options options = Aan.Parse(["aan", "-m", "x", "netdir"]);

        Assert.Equal(0, options.MaxTo);
        Assert.False(options.Usage);
    }

    [Theory]
    [InlineData("aan")]
    [InlineData("aan", "one", "two")]
    [InlineData("aan", "-z", "netdir")]
    [InlineData("aan", "-m")]
    public void BadFlagsOrArgumentsAreUsage(params string[] argv) => Assert.True(Aan.Parse(argv).Usage);

    private static async Task<string> ReadExactAsync(Process process, int fd, int count)
    {
        var data = new List<byte>();
        while (data.Count < count)
        {
            ReadOnlyMemory<byte> read = await process.ReadAsync(fd, count - data.Count);
            if (read.IsEmpty)
            {
                throw new IOException("short read");
            }

            data.AddRange(read.ToArray());
        }

        return Encoding.UTF8.GetString([.. data]);
    }

    private static async Task<string> ReadFileAsync(Process process, string path)
    {
        int fd = await process.OpenAsync(path, NinePConstants.OREAD);
        ReadOnlyMemory<byte> read = await process.ReadAsync(fd, 256);
        await process.CloseAsync(fd);
        return Encoding.UTF8.GetString(read.Span);
    }

    // A loopback proxy whose current call can be dropped while its listener stays, so the
    // client reconnects to the same address.
    private sealed class Proxy : IAsyncDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly TcpClient?[] active = new TcpClient?[2];
        private readonly CancellationTokenSource stop = new();
        private readonly Task accepting;
        private readonly int target;

        public Proxy(int target)
        {
            this.target = target;
            listener.Start();
            accepting = AcceptAsync();
        }

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public void Drop()
        {
            lock (active)
            {
                foreach (TcpClient? client in active)
                {
                    client?.Dispose();
                }

                Array.Clear(active);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            listener.Stop();
            Drop();
            try
            {
                await accepting;
            }
            catch (OperationCanceledException)
            {
            }
        }

        private async Task AcceptAsync()
        {
            while (!stop.IsCancellationRequested)
            {
                TcpClient downstream;
                try
                {
                    downstream = await listener.AcceptTcpClientAsync(stop.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                var upstream = new TcpClient();
                try
                {
                    await upstream.ConnectAsync(IPAddress.Loopback, target, stop.Token);
                }
                catch (SocketException)
                {
                    downstream.Dispose();
                    upstream.Dispose();
                    continue;
                }

                lock (active)
                {
                    active[0] = downstream;
                    active[1] = upstream;
                }

                _ = PumpAsync(downstream, upstream, stop.Token);
            }
        }

        private async Task PumpAsync(TcpClient downstream, TcpClient upstream, CancellationToken cancellationToken)
        {
            using (downstream)
            using (upstream)
            {
                NetworkStream a = downstream.GetStream();
                NetworkStream b = upstream.GetStream();
                try
                {
                    await Task.WhenAny(
                        a.CopyToAsync(b, cancellationToken),
                        b.CopyToAsync(a, cancellationToken));
                }
                catch (Exception error) when (error is IOException or OperationCanceledException)
                {
                }
            }
        }
    }
}
