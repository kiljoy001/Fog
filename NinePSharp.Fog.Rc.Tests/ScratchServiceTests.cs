using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Client;
using NinePSharp.Fog.Gefs;
using NinePSharp.Interfaces;
using NinePSharp.Messages;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// fog scratch: a scratch store served without authentication to a harness on this machine, each
// label a blank root made on its first attach and owned by the user who attached, and main, the
// blank base, never served. Only who can reach the address is kept out: a unix socket the user's
// alone from the moment it exists, or loopback.
public sealed class ScratchServiceTests : IDisposable
{
    private const uint MessageSize = 8192;

    private readonly string directory = Directory.CreateTempSubdirectory("fog-scratchsrv-").FullName;

    public void Dispose() => Directory.Delete(directory, recursive: true);

    [Theory]
    [InlineData("-l unix!/s", "unix!/s", "/home/glenda/.fog/agents.gefs", "glenda")]
    [InlineData("-s /x.gefs -u bob -l tcp!127.0.0.1!1", "tcp!127.0.0.1!1", "/x.gefs", "bob")]
    [InlineData("-l a -l b", "b", "/home/glenda/.fog/agents.gefs", "glenda")]
    public void ArgumentsAreAnAddressAStoreAndAnOwner(string args, string address, string store, string owner)
        => Assert.Equal((address, store, owner), ScratchService.Arguments(args.Split(' '), Machine()));

    [Theory]
    [InlineData("")]
    [InlineData("-s /x.gefs")]
    [InlineData("-l")]
    [InlineData("-l unix!/s -x y")]
    [InlineData("-l unix!/s extra")]
    public void AnythingElseIsAUsageError(string args)
        => Assert.Null(ScratchService.Arguments(args.Length == 0 ? [] : args.Split(' '), Machine()));

    [Fact]
    public async Task AUsageErrorPrintsTheUsage()
    {
        var error = new MemoryStream();
        Assert.Equal(1, await ScratchService.RunAsync(["-x"], Machine(error), CancellationToken.None));
        Assert.Equal(ScratchService.Usage, Encoding.UTF8.GetString(error.ToArray()));
    }

    [Theory]
    [InlineData("agents", true)]
    [InlineData("fix-1.run_2", true)]
    [InlineData("a", true)]
    [InlineData("", false)]
    [InlineData("main", false)]
    [InlineData("dump", false)]
    [InlineData("%agents", false)]
    [InlineData(".hidden", false)]
    [InlineData("a/b", false)]
    [InlineData("..", false)]
    [InlineData("a b", false)]
    [InlineData("é", false)]
    [InlineData("a\0", false)]
    public void ALabelIsAPlainTokenNotMainOrDump(string label, bool taken)
        => Assert.Equal(taken, ScratchService.Label(label));

    [Fact]
    public void ALabelIsAtMost64Characters()
    {
        Assert.True(ScratchService.Label(new string('a', 64)));
        Assert.False(ScratchService.Label(new string('a', 65)));
    }

    // The socket is made where no one else can reach it, and only then put at its path; the
    // directory it was made in is gone, and closing removes the socket.
    [Fact]
    public void AUnixSocketIsTheUsersAlone()
    {
        string path = Path.Combine(directory, "sock");
        using (ScratchService.Listener listener = ScratchService.Listen($"unix!{path}"))
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            Assert.Equal(["sock"], Directory.EnumerateFileSystemEntries(directory).Select(Path.GetFileName));
        }

        Assert.False(File.Exists(path));
    }

    [Fact]
    public void AUnixSocketIsNotMadeOverWhatIsThere()
    {
        string path = Path.Combine(directory, "taken");
        File.WriteAllText(path, "mine");
        Assert.Contains("exists", Assert.Throws<IOException>(() => ScratchService.Listen($"unix!{path}")).Message, StringComparison.Ordinal);
        Assert.Equal("mine", File.ReadAllText(path));
        Directory.CreateDirectory(Path.Combine(directory, "dir"));
        Assert.Throws<IOException>(() => ScratchService.Listen($"unix!{Path.Combine(directory, "dir")}"));
        Assert.Equal(["dir", "taken"], Directory.EnumerateFileSystemEntries(directory).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("tcp!127.0.0.1!0")]
    [InlineData("tcp!localhost!0")]
    [InlineData("tcp!::1!0")]
    public void TcpIsServedOnLoopback(string address)
    {
        using ScratchService.Listener listener = ScratchService.Listen(address);
        Assert.True(IPAddress.IsLoopback(((IPEndPoint)listener.Socket.LocalEndPoint!).Address));
    }

    [Theory]
    [InlineData("tcp!0.0.0.0!15999", "not a loopback address")]
    [InlineData("tcp!192.168.1.1!15999", "not a loopback address")]
    [InlineData("tcp!example.com!15999", "bad host")]
    [InlineData("tcp!127.0.0.1!http", "bad address")]
    [InlineData("tcp!127.0.0.1!65536", "bad address")]
    [InlineData("tcp!127.0.0.1!-1", "bad address")]
    [InlineData("tcp!127.0.0.1", "bad address")]
    [InlineData("unix!", "bad address")]
    [InlineData("/path", "bad address")]
    [InlineData("net!127.0.0.1!1", "bad address")]
    public void AnyOtherAddressIsRefused(string address, string why)
        => Assert.Contains(why, Assert.Throws<FormatException>(() => ScratchService.Listen(address)).Message, StringComparison.Ordinal);

    // The first attach to a label makes it a blank root the attaching user owns; the next is the
    // same fork, whoever makes it, and another label is another fork.
    [Fact]
    public async Task EachLabelIsABlankRootItsFirstUserOwns()
    {
        await using Served served = await ServeAsync();
        await using (Client glenda = await served.ConnectAsync())
        {
            Assert.Null(await glenda.AttachAsync(1, "glenda", "fix1"));
            Assert.Equal("glenda glenda", await glenda.OwnersAsync(1));
            Assert.Empty(await glenda.NamesAsync(1));
            Assert.Null(await glenda.CreateAsync(1, 2, "work", directory: true));
            Assert.Null(await glenda.CreateAsync(1, 3, "notes", directory: false));
            Assert.Null(await glenda.ErrorAsync(new Twrite(glenda.Tag, 3, 0, "kept"u8.ToArray())));
        }

        await using Client bob = await served.ConnectAsync();
        Assert.Null(await bob.AttachAsync(1, "bob", "fix1"));
        Assert.Equal("glenda glenda", await bob.OwnersAsync(1));
        Assert.Equal(["notes", "work"], await bob.NamesAsync(1));
        Assert.NotNull(await bob.CreateAsync(1, 2, "bobs", directory: false));
        Assert.Null(await bob.AttachAsync(5, "bob", "fix2"));
        Assert.Equal("bob bob", await bob.OwnersAsync(5));
        Assert.Empty(await bob.NamesAsync(5));
    }

    // main stays blank: it, dump and the permit are refused, as is a name that is not a label, and
    // without authentication there is no auth file.
    [Theory]
    [InlineData("")]
    [InlineData("main")]
    [InlineData("dump")]
    [InlineData("%fix1")]
    [InlineData("%main")]
    [InlineData("a/b")]
    public async Task AnAttachToAnythingButALabelIsRefused(string aname)
    {
        await using Served served = await ServeAsync();
        await using Client client = await served.ConnectAsync();
        Assert.Contains("is not a scratch label", await client.AttachAsync(1, "glenda", aname), StringComparison.Ordinal);
        Assert.Equal("authentication failed", await client.ErrorAsync(new Tauth(client.Tag, 9, "glenda", "fix1")));
        Assert.Null(await client.AttachAsync(1, "glenda", "fix1"));
        Assert.Empty(await client.NamesAsync(1));
    }

    // Attaches racing to a new label make it once, owned by one of them, and each is served it.
    [Fact]
    public async Task AttachesRacingToALabelMakeItOnce()
    {
        await using Served served = await ServeAsync();
        Client[] clients = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => served.ConnectAsync()));
        string?[] errors = await Task.WhenAll(clients.Select((c, i) => c.AttachAsync(1, $"user{i}", "raced")));
        Assert.All(errors, Assert.Null);
        string[] owners = await Task.WhenAll(clients.Select(c => c.OwnersAsync(1)));
        Assert.Single(owners.Distinct(StringComparer.Ordinal));
        Assert.Matches("^user[0-7] user[0-7]$", owners[0]);
        foreach (Client c in clients)
        {
            await c.DisposeAsync();
        }
    }

    // What a fork holds is kept across the service's runs, in the store it was given.
    [Fact]
    public async Task AForkIsKeptAcrossRuns()
    {
        string store = Path.Combine(directory, "agents.gefs");
        await using (Served first = await ServeAsync(store))
        await using (Client client = await first.ConnectAsync())
        {
            Assert.Null(await client.AttachAsync(1, "glenda", "kept"));
            Assert.Null(await client.CreateAsync(1, 2, "state", directory: true));
        }

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(store));
        await using Served second = await ServeAsync(store);
        await using Client again = await second.ConnectAsync();
        Assert.Null(await again.AttachAsync(1, "glenda", "kept"));
        Assert.Equal(["state"], await again.NamesAsync(1));
    }

    // fog scratch's own run: it says where it serves, and once cancelled commits the store and
    // removes its socket; a store it cannot open is reported.
    [Fact]
    public async Task ARunServesUntilCancelledThenRemovesItsSocket()
    {
        string socket = Path.Combine(directory, "s");
        string store = Path.Combine(directory, "run.gefs");
        var error = new SignalledStream();
        using var stop = new CancellationTokenSource();
        Task<int> run = ScratchService.RunAsync(["-s", store, "-l", $"unix!{socket}"], Machine(error), stop.Token);
        await error.Written.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal($"fog scratch: serving {store} on unix!{socket}\n", error.Text);
        await using (var client = new Client(new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)))
        {
            await client.Socket.ConnectAsync(new UnixDomainSocketEndPoint(socket));
            await client.VersionAsync();
            Assert.Null(await client.AttachAsync(1, "glenda", "run"));
            Assert.Null(await client.CreateAsync(1, 2, "made", directory: true));
        }

        await stop.CancelAsync();
        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.False(File.Exists(socket));

        await using Served served = await ServeAsync(store);
        await using Client check = await served.ConnectAsync();
        Assert.Null(await check.AttachAsync(1, "glenda", "run"));
        Assert.Equal(["made"], await check.NamesAsync(1));
    }

    [Fact]
    public async Task ARunThatCannotServeSaysWhy()
    {
        var error = new MemoryStream();
        File.WriteAllText(Path.Combine(directory, "taken"), "mine");
        Assert.Equal(1, await ScratchService.RunAsync(["-s", Path.Combine(directory, "a.gefs"), "-l", $"unix!{Path.Combine(directory, "taken")}"], Machine(error), CancellationToken.None));
        Assert.StartsWith("fog scratch: ", Encoding.UTF8.GetString(error.ToArray()), StringComparison.Ordinal);
        Assert.Contains("exists", Encoding.UTF8.GetString(error.ToArray()), StringComparison.Ordinal);

        error.SetLength(0);
        Assert.Equal(1, await ScratchService.RunAsync(["-s", Path.Combine(directory, "b.gefs"), "-l", "tcp!10.1.2.3!1"], Machine(error), CancellationToken.None));
        Assert.Contains("not a loopback address", Encoding.UTF8.GetString(error.ToArray()), StringComparison.Ordinal);
    }

    private static Local Machine(Stream? error = null) => new()
    {
        Input = Stream.Null,
        Output = Stream.Null,
        Error = error ?? Stream.Null,
        Directory = "/home/glenda",
        Environment = _ => null,
        LoginName = "glenda",
        ReadPassword = (_, _) => ValueTask.FromResult<string?>(null),
        ReadConsole = _ => ValueTask.FromResult<string?>(null),
        WriteConsole = (_, _) => ValueTask.CompletedTask,
        Scratch = "/home/glenda/.fog/scratch.gefs",
    };

    private async Task<Served> ServeAsync(string? store = null)
    {
        GefsServer server = ScratchService.Open(store ?? Path.Combine(directory, $"{Guid.NewGuid():N}.gefs"), "glenda");
        ScratchService.Listener listener = ScratchService.Listen("tcp!127.0.0.1!0");
        var stop = new CancellationTokenSource();
        Task serving = ScratchService.ServeAsync(listener.Socket, server, "glenda", stop.Token);
        return await Task.FromResult(new Served(server, listener, stop, serving));
    }

    // A service on loopback, stopped and its store closed when disposed.
    private sealed class Served(GefsServer server, ScratchService.Listener listener, CancellationTokenSource stop, Task serving) : IAsyncDisposable
    {
        public async Task<Client> ConnectAsync()
        {
            var client = new Client(new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp));
            await client.Socket.ConnectAsync((IPEndPoint)listener.Socket.LocalEndPoint!);
            await client.VersionAsync();
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            await serving.WaitAsync(TimeSpan.FromSeconds(30));
            listener.Dispose();
            server.Sync();
            server.Dispose();
            stop.Dispose();
        }
    }

    // A harness's end of a connection, attaching with no auth file as Inferno's mount -A does.
    private sealed class Client(Socket socket) : IAsyncDisposable
    {
        private NetworkStream? stream;
        private ushort tag;

        public Socket Socket => socket;

        public ushort Tag => ++tag;

        private NetworkStream Stream => stream ??= new NetworkStream(socket, ownsSocket: true);

        public async ValueTask DisposeAsync()
        {
            if (stream is not null)
            {
                await stream.DisposeAsync();
            }

            socket.Dispose();
        }

        public async Task VersionAsync() => Assert.Equal((byte)MessageTypes.Rversion, (await CallAsync(new Tversion(NinePConstants.NoTag, MessageSize, "9P2000")))[4]);

        public Task<string?> AttachAsync(uint fid, string user, string aname) => ErrorAsync(new Tattach(Tag, fid, NinePConstants.NoFid, user, aname));

        // fid made a clone of parent, then created there, as a directory or a file to write.
        public async Task<string?> CreateAsync(uint parent, uint fid, string name, bool directory)
        {
            Assert.Equal((byte)MessageTypes.Rwalk, (await CallAsync(new Twalk(Tag, parent, fid, [])))[4]);
            return await ErrorAsync(new Tcreate(Tag, fid, name, directory ? 0x80000000 | 0b111_111_101 : 0b110_110_100, directory ? NinePConstants.OREAD : NinePConstants.OWRITE));
        }

        // The owner and group of what fid names.
        public async Task<string> OwnersAsync(uint fid)
        {
            byte[] reply = await CallAsync(new Tstat(Tag, fid));
            Assert.Equal((byte)MessageTypes.Rstat, reply[4]);
            int at = 9;
            Stat stat = new(reply, ref at);
            return $"{stat.Uid} {stat.Gid}";
        }

        public async Task<string[]> NamesAsync(uint directory)
        {
            const uint Listing = 0x7FFF0000;
            Assert.Equal((byte)MessageTypes.Rwalk, (await CallAsync(new Twalk(Tag, directory, Listing, [])))[4]);
            Assert.Null(await ErrorAsync(new Topen(Tag, Listing, NinePConstants.OREAD)));
            var names = new List<string>();
            for (ulong offset = 0; ;)
            {
                byte[] data = new Rread(await CallAsync(new Tread(Tag, Listing, offset, MessageSize - 24))).Data.ToArray();
                if (data.Length == 0)
                {
                    break;
                }

                for (int at = 0; at < data.Length;)
                {
                    names.Add(new Stat(data, ref at).Name);
                }

                offset += (ulong)data.Length;
            }

            Assert.Null(await ErrorAsync(new Tclunk(Tag, Listing)));
            return [.. names.Order(StringComparer.Ordinal)];
        }

        public async Task<string?> ErrorAsync(ISerializable message)
        {
            byte[] reply = await CallAsync(message);
            return reply[4] == (byte)MessageTypes.Rerror ? new Rerror(reply).Ename : null;
        }

        private async Task<byte[]> CallAsync(ISerializable message)
        {
            byte[] bytes = new byte[message.Size];
            message.WriteTo(bytes);
            await Stream.WriteAsync(bytes);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            byte[] size = new byte[4];
            await Stream.ReadExactlyAsync(size, deadline.Token);
            byte[] reply = new byte[BinaryPrimitives.ReadUInt32LittleEndian(size)];
            size.CopyTo(reply, 0);
            await Stream.ReadExactlyAsync(reply.AsMemory(4), deadline.Token);
            return reply;
        }
    }

    // fog scratch's error stream: what it wrote, and a signal once it has written.
    private sealed class SignalledStream : MemoryStream
    {
        public TaskCompletionSource Written { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Text => Encoding.UTF8.GetString(ToArray());

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            await base.FlushAsync(cancellationToken);
            Written.TrySetResult();
        }
    }
}
