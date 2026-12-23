using System.Net;
using System.Net.Sockets;
using System.Text;
using NinePSharp.Fog.Gefs;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Client;

// fog scratch: a scratch store served over 9P to a harness on this machine, such as Purgatorio's
// agent, as gefs -A serves one, with no authentication. An attach names a label: the first attach
// to one makes it a blank fork of main, owned by the user who attached, and later attaches serve
// the same fork; main itself, a permit and a name that is not a plain token are refused, so main
// stays blank. The harness builds what it needs within its fork, and nothing it does reaches the
// machine's own files. With no authentication, only who can reach the address is kept out: a unix
// socket is the user's alone, and tcp is served on loopback only, to every user of the machine.
public static class ScratchService
{
    internal const string Usage = "usage: fog scratch [-s store] [-u owner] -l unix!path|tcp!127.0.0.1!port\n";

    // As /bin/mcp takes a gefs label: 1-64 of [A-Za-z0-9._-], here not starting with a dot.
    private const int MaxLabel = 64;

    // Serves until cancelled, then commits the store and removes the socket it made.
    public static async Task<int> RunAsync(string[] args, Local local, CancellationToken cancellationToken)
    {
        if (Arguments(args, local) is not { } given)
        {
            await WriteAsync(local.Error, Usage);
            return 1;
        }

        try
        {
            using GefsServer server = Open(given.Store, given.Owner);
            using Listener listener = Listen(given.Address);
            await WriteAsync(local.Error, $"fog scratch: serving {given.Store} on {given.Address}\n");
            await ServeAsync(listener.Socket, server, given.Owner, cancellationToken);
            server.Sync();
            return 0;
        }
        catch (Exception error) when (error is IOException or SocketException or GefsException or FormatException or UnauthorizedAccessException)
        {
            await WriteAsync(local.Error, $"fog scratch: {error.Message}\n");
            return 1;
        }
    }

    // fog scratch's options: -l, the address, and -s and -u, the store and the user it is reamed
    // for, by default ~/.fog/agents.gefs, beside rcpu's store, and the login name.
    internal static (string Address, string Store, string Owner)? Arguments(string[] args, Local local)
    {
        string? address = null;
        string store = Path.Combine(Path.GetDirectoryName(local.Scratch)!, "agents.gefs");
        string owner = local.LoginName;
        if (args.Length % 2 != 0)
        {
            return null;
        }

        for (int i = 0; i < args.Length; i += 2)
        {
            switch (args[i])
            {
                case "-l":
                    address = args[i + 1];
                    break;
                case "-s":
                    store = args[i + 1];
                    break;
                case "-u":
                    owner = args[i + 1];
                    break;
                default:
                    return null;
            }
        }

        return address is null ? null : (address, store, owner);
    }

    // The store, reamed for the owner if there is none. Every user the harness names is one the
    // store has; only the owner is in adm, and only fog scratch attaches as the owner with the permit.
    internal static GefsServer Open(string path, string owner)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Func<string, string, bool> inGroup = (member, group) => member == group || (group == "adm" && member == owner);
        return File.Exists(path)
            ? GefsServer.Open(path, inGroup, TimeProvider.System)
            : GefsServer.Create(path, Scratch.Blocks, GefsServer.Arenas(Scratch.Blocks), owner, inGroup, TimeProvider.System);
    }

    // unix!path, a socket made the user's alone before it is put at path, or tcp!host!port on a
    // loopback address.
    internal static Listener Listen(string address)
    {
        string[] parts = address.Split('!');
        if (parts is ["unix", { Length: > 0 } path])
        {
            return Unix(Path.GetFullPath(path));
        }

        if (parts is ["tcp", var host, var port] && int.TryParse(port, out int n) && n is >= 0 and <= ushort.MaxValue)
        {
            IPAddress ip = host == "localhost" ? IPAddress.Loopback : IPAddress.TryParse(host, out IPAddress? parsed) ? parsed : throw new FormatException($"bad host {host}");
            if (!IPAddress.IsLoopback(ip))
            {
                throw new FormatException($"{host} is not a loopback address: with no authentication, fog scratch serves only this machine");
            }

            Socket? socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                socket.Bind(new IPEndPoint(ip, n));
                socket.Listen();
                var listener = new Listener(socket, null);
                socket = null;
                return listener;
            }
            finally
            {
                socket?.Dispose();
            }
        }

        throw new FormatException($"bad address {address}");
    }

    // Each connection served by a GefsConn of its own, as gefs -A serves it, until cancelled; then
    // each is let finish.
    internal static async Task ServeAsync(Socket listener, GefsServer server, string owner, CancellationToken cancellationToken)
    {
        using var labels = new Labels(server, owner);
        Func<string, string, Task> attaching = labels.AttachAsync;
        var serving = new List<Task>();
        try
        {
            while (true)
            {
                Socket call = await listener.AcceptAsync(cancellationToken);
                serving.RemoveAll(t => t.IsCompleted);
                serving.Add(Task.Run(() => ConnAsync(call, server, attaching), CancellationToken.None));
            }
        }
        catch (OperationCanceledException)
        {
        }

        listener.Close();
        await Task.WhenAll(serving);
    }

    // A label a harness may attach: a plain token, and neither main, which stays blank, nor dump.
    internal static bool Label(string aname)
        => aname.Length is > 0 and <= MaxLabel && aname[0] != '.' && aname is not ("main" or "dump")
            && aname.All(c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '-');

    private static async Task ConnAsync(Socket call, GefsServer server, Func<string, string, Task> attaching)
    {
        using (call)
        await using (var stream = new NetworkStream(call, ownsSocket: false))
        {
            await new GefsConn(server, n => ReadnAsync(stream, n), reply => stream.WriteAsync(reply).AsTask(), () => throw new IOException("authentication failed"), noauth: true, attaching).ServeAsync();
        }
    }

    // readn: n bytes, or fewer at the end of the connection.
    private static async Task<byte[]> ReadnAsync(Stream stream, int n)
    {
        byte[] all = new byte[n];
        int got = 0;
        try
        {
            for (int more; got < n && (more = await stream.ReadAsync(all.AsMemory(got))) > 0;)
            {
                got += more;
            }
        }
        catch (IOException)
        {
        }

        return all[..got];
    }

    // A unix socket bound in a directory only the user can enter, made the user's alone, and only
    // then put at path, so no one else can connect between the bind and the chmod.
    private static Listener Unix(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
        {
            throw new IOException($"{path} exists; remove it if no fog scratch serves it");
        }

        string hidden = $"{path}.{Environment.ProcessId}.d";
        Directory.CreateDirectory(hidden, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            string bound = Path.Combine(hidden, "s");
            Socket? socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                socket.Bind(new UnixDomainSocketEndPoint(bound));
                File.SetUnixFileMode(bound, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                File.Move(bound, path);
                socket.Listen();
                var listener = new Listener(socket, path);
                socket = null;
                return listener;
            }
            finally
            {
                socket?.Dispose();
            }
        }
        finally
        {
            Directory.Delete(hidden, recursive: true);
        }
    }

    private static async Task WriteAsync(Stream stream, string text)
    {
        await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
        await stream.FlushAsync();
    }

    // The attaches connections make: a label of the store, made a blank fork of main owned by the
    // user who first attaches to it, one label at a time.
    internal sealed class Labels(GefsServer server, string owner) : IDisposable
    {
        private readonly SemaphoreSlim gate = new(1, 1);

        public void Dispose() => gate.Dispose();

        public async Task AttachAsync(string aname, string uname)
        {
            if (!Label(aname))
            {
                throw new GefsException($"fog scratch: {(aname.Length == 0 ? "main" : aname)} is not a scratch label; attach one of 1-64 of [A-Za-z0-9._-], not main or dump");
            }

            await gate.WaitAsync();
            try
            {
                try
                {
                    server.Snap("main", aname, true);
                }
                catch (GefsException error) when (error.Message.EndsWith("already exists", StringComparison.Ordinal))
                {
                    return;
                }

                GefsFs fs = server.Attach($"%{aname}", owner);
                await fs.WStatAsync(fs.Root, ResourceWStat.Unchanged() with { User = uname, Group = uname }, new ResourceOperationContext(new ResourceOperationId("fog scratch", 1), 0, owner), CancellationToken.None);
                server.Sync();
            }
            finally
            {
                gate.Release();
            }
        }
    }

    // A listening socket, and the unix socket's path it removes when it is closed.
    internal sealed class Listener(Socket socket, string? path) : IDisposable
    {
        public Socket Socket => socket;

        public void Dispose()
        {
            socket.Dispose();
            if (path is not null)
            {
                File.Delete(path);
            }
        }
    }
}
