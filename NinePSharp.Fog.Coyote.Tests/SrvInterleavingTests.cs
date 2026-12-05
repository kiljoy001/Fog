using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Coyote;
using Microsoft.Coyote.SystematicTesting;
using Microsoft.Extensions.Logging.Abstractions;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Parser;
using NinePSharp.Server;
using NinePSharp.Server.FileSystem;
using Xunit;

namespace NinePSharp.Fog.Coyote.Tests;

// srv(1) mounts a 9P server several times at once.  The post in /srv, the mount-table
// replacement and the descriptor leases are the shared state a race would corrupt.
public sealed class SrvInterleavingTests
{
    [Fact]
    public void ConcurrentSrvMountsAndReadsAreRaceFree()
    {
        var configuration = Configuration.Create()
            .WithTestingIterations(100)
            .WithMaxSchedulingSteps(10000)
            .WithMemoryAccessRaceCheckingEnabled(true);
        using var engine = TestingEngine.Create(configuration, BodyAsync);
        engine.Run();
        Assert.True(
            engine.TestReport.NumOfFoundBugs == 0,
            string.Join(Environment.NewLine, engine.TestReport.BugReports) + Environment.NewLine + engine.ReproducibleTrace);
    }

    private static async Task BodyAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var stop = new CancellationTokenSource();
        Task serving = ServeAsync(listener, stop.Token);
        try
        {
            FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(Commands.Commands.All), "glenda");
            Process init = await kernel.BootAsync();
            const int Count = 8;

            for (int i = 0; i < Count; i++)
            {
                int n = i;
                init.Fork(
                    RforkFlags.Proc | RforkFlags.Fdg,
                    child => child.ExecAsync("/bin/srv", ["srv", "-n", "-m", $"tcp!127.0.0.1!{port}", $"p{n}", $"/n/p{n}"]));
            }

            for (int i = 0; i < Count; i++)
            {
                Assert.Equal(string.Empty, (await init.WaitAsync()).Message);
            }

            for (int i = 0; i < Count; i++)
            {
                int fd = await init.OpenAsync($"/n/p{i}/hello", NinePSharp.Constants.NinePConstants.OREAD);
                ReadOnlyMemory<byte> read = await init.ReadAsync(fd, 64);
                await init.CloseAsync(fd);
                Assert.Equal("world\n", Encoding.UTF8.GetString(read.Span));
            }
        }
        finally
        {
            await stop.CancelAsync();
            listener.Stop();
            try
            {
                await serving;
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private static async Task ServeAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        var root = new NinePDir("/");
        root.AddChild(new NinePFile("hello", "world\n"u8.ToArray()));
        var dispatcher = new NinePFSDispatcher(NullLogger<NinePFSDispatcher>.Instance, new FileSystemBackend(root));
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _ = Task.Run(
                async () =>
                {
                    using (client)
                    {
                        await using NetworkStream stream = client.GetStream();
                        await new NinePConnectionProcessor(NullLogger.Instance, dispatcher)
                            .ProcessStreamAsync(stream, null, new NinePConnectionProcessor.ClientSession(), cancellationToken);
                    }
                },
                CancellationToken.None);
        }
    }
}
