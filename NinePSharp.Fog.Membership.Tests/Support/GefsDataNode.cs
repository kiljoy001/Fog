using System.Net;
using System.Net.Sockets;
using NinePSharp.Fog.Gefs;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Membership.Tests.Support;

/// <summary>
/// The cluster's data node in a test: Fog's gefs over a store file, served on loopback tcp as
/// gefs -a serves it, each connection a GefsConn of its own. Attaches take no authentication
/// here (gefs -A); the data node's factotum is the deployment's, not the table's.
/// </summary>
internal sealed class GefsDataNode : IAsyncDisposable
{
    private readonly string path = Path.Combine(Path.GetTempPath(), $"fog-datanode-{Guid.NewGuid():N}");
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();
    private readonly List<TcpClient> clients = [];
    private readonly Task accepting;
    private GefsServer server;

    internal GefsDataNode()
    {
        server = GefsServer.Create(path, 2048, 1, "adm", (user, group) => user == group, TimeProvider.System);
        listener.Start();
        accepting = Task.Run(AcceptAsync);
    }

    public async ValueTask DisposeAsync()
    {
        await stop.CancelAsync();
        listener.Stop();
        lock (clients)
        {
            foreach (TcpClient client in clients)
            {
                client.Dispose();
            }
        }

        try
        {
            await accepting;
        }
        catch (OperationCanceledException)
        {
        }

        server.Dispose();
        File.Delete(path);
        stop.Dispose();
    }

    /// <summary>Opens a new connection to the data node.</summary>
    internal async Task<Stream> ConnectAsync(CancellationToken cancellation)
    {
        var client = new TcpClient();
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, cancellation);
        return client.GetStream();
    }

    /// <summary>
    /// A silo's own Fog kernel with the data node's main tree mounted on <c>/n</c>, as 9fs
    /// would mount it: one connection, held for as long as the mount is, which
    /// <paramref name="tap"/> may stand in front of.
    /// </summary>
    internal async Task<Process> MountAsync(Func<Stream, Stream>? tap = null, bool create = true)
    {
        Process silo = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "adm").BootAsync();
        Stream line = await ConnectAsync(default);
        await silo.MountStreamAsync(tap is null ? line : tap(line), "/n", create ? MountFlags.Replace | MountFlags.Create : MountFlags.Replace, "main");
        return silo;
    }

    /// <summary>The cluster's table as a silo with a mount of its own reaches it.</summary>
    internal async Task<FogMembershipMountSlots> SlotsAsync() => new(await MountAsync(), "/n/cluster");

    /// <summary>Commits the store and loads it again from its file, as a restarted data node would.</summary>
    internal void Restart()
    {
        lock (clients)
        {
            server.Sync();
            server.Dispose();
            server = GefsServer.Open(path, (user, group) => user == group, TimeProvider.System);
        }
    }

    private static async Task<byte[]> ReadnAsync(NetworkStream stream, int n)
    {
        byte[] buffer = new byte[n];
        int got = 0;
        while (got < n)
        {
            int read;
            try
            {
                read = await stream.ReadAsync(buffer.AsMemory(got, n - got));
            }
            catch (IOException)
            {
                read = 0;
            }

            if (read == 0)
            {
                break;
            }

            got += read;
        }

        return buffer[..got];
    }

    private async Task AcceptAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(stop.Token);
            }
            catch (Exception error) when (error is OperationCanceledException or SocketException or ObjectDisposedException)
            {
                return;
            }

            GefsServer serving;
            lock (clients)
            {
                clients.Add(client);
                serving = server;
            }

            NetworkStream stream = client.GetStream();
            var conn = new GefsConn(
                serving,
                n => ReadnAsync(stream, n),
                reply => stream.WriteAsync(reply).AsTask(),
                () => throw new InvalidOperationException("no auth"),
                noauth: true);
            _ = Task.Run(async () =>
            {
                try
                {
                    await conn.ServeAsync();
                }
                finally
                {
                    client.Dispose();
                }
            });
        }
    }
}
