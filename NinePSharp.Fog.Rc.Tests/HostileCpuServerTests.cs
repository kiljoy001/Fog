using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NinePSharp.Constants;
using NinePSharp.Fog.Client;
using NinePSharp.Fog.Rc.Tests.Support;
using NinePSharp.Interfaces;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using NinePSharp.Server;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// The host fog calls is not trusted with the machine's files: a cpu server that speaks raw 9P to
// fog's export, as infernode's export_hostile_test and styxservers_hostile_test speak to theirs,
// meets only the session's scratch fork at /root. Each case tries a way out of it, and then the
// machine's files are as they were: the directory the fork was seeded from, and the one above it,
// which holds a secret the host is never to reach.
public sealed class HostileCpuServerTests : IDisposable
{
    private const uint MessageSize = 8192;
    private const uint Root = 0;
    private const uint Fork = 1;

    private readonly string above = System.IO.Directory.CreateTempSubdirectory("fog-above-").FullName;
    private readonly string local;
    private readonly TempScratch scratch = new();

    public HostileCpuServerTests()
    {
        local = Path.Combine(above, "local");
        System.IO.Directory.CreateDirectory(local);
        File.WriteAllText(Path.Combine(above, "secret.txt"), "the machine's");
        File.WriteAllText(Path.Combine(local, "inside.txt"), "seeded");
    }

    public void Dispose()
    {
        scratch.Dispose();
        System.IO.Directory.Delete(above, recursive: true);
    }

    // .. at the fork's root is the root, however many there are: the secret above the directory is
    // not found, and what the seed holds still is.
    [Fact]
    public async Task DotDotAtTheForksRootIsTheRoot()
    {
        await using Host host = await ServeAsync();
        Assert.Equal(5, (await host.WalkAsync(Fork, 2, "..", "..", "..", "..", "..")).Length);
        Assert.Empty(await host.WalkAsync(2, 3, "secret.txt"));
        Assert.Single(await host.WalkAsync(2, 4, "inside.txt"));
        Assert.Equal("seeded", await host.ReadAllAsync(4));
        Unchanged();
    }

    // A name that would leave the fork on the machine, an absolute path among them, names nothing
    // in it, and makes nothing: gefs takes no name with a slash.
    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("ABOVE/secret.txt")]
    [InlineData("a/b")]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData("nul\0name")]
    public async Task ANameThatWouldLeaveTheForkFindsAndMakesNothing(string name)
    {
        name = name.Replace("ABOVE", above, StringComparison.Ordinal);
        await using Host host = await ServeAsync();
        if (name is not ("" or "." or ".."))
        {
            Assert.Empty(await host.WalkAsync(Fork, 2, name));
        }

        await host.CloneAsync(Fork, 3);
        Assert.NotNull(await host.ErrorAsync(new Tcreate(host.Tag, 3, name, 0b110_110_110, NinePConstants.OWRITE)));
        Unchanged();
    }

    // A backslash is a character of a name, in gefs as in Plan 9: the file is the fork's, and the
    // machine's files are as they were.
    [Fact]
    public async Task ABackslashIsPartOfAName()
    {
        await using Host host = await ServeAsync();
        await host.CloneAsync(Fork, 2);
        Assert.Null(await host.ErrorAsync(new Tcreate(host.Tag, 2, "..\\secret.txt", 0b110_110_110, NinePConstants.OWRITE)));
        Assert.Null(await host.ErrorAsync(new Twrite(host.Tag, 2, 0, "in the fork"u8.ToArray())));
        Assert.Equal(["..\\secret.txt", "inside.txt"], (await host.NamesAsync(Fork)).Order(StringComparer.Ordinal));
        Unchanged();
    }

    // A rename out of the fork is refused as gefs refuses a name with a slash in it; the file stays.
    [Theory]
    [InlineData("../escaped")]
    [InlineData("/tmp/fog-escaped")]
    [InlineData("x/y")]
    [InlineData("..")]
    public async Task ARenameOutOfTheForkIsRefused(string name)
    {
        await using Host host = await ServeAsync();
        await host.CloneAsync(Fork, 2);
        Assert.Null(await host.ErrorAsync(new Tcreate(host.Tag, 2, "made", 0b110_110_110, NinePConstants.OWRITE)));
        Assert.Null(await host.ErrorAsync(new Twrite(host.Tag, 2, 0, "made in the fork"u8.ToArray())));
        Assert.NotNull(await host.ErrorAsync(new Twstat(host.Tag, 2, Rename(name))));
        Assert.Single(await host.WalkAsync(Fork, 3, "made"));
        Assert.False(File.Exists("/tmp/fog-escaped"));
        Unchanged();
    }

    // Removing a seeded file, or every file the host can find, removes them from the fork alone;
    // the fork's root is not removed.
    [Fact]
    public async Task RemovesReachOnlyTheFork()
    {
        await using Host host = await ServeAsync();
        await host.WalkAsync(Fork, 2, "inside.txt");
        Assert.Null(await host.ErrorAsync(new Tremove(host.Tag, 2)));
        Assert.Empty(await host.WalkAsync(Fork, 3, "inside.txt"));
        await host.CloneAsync(Fork, 4);
        Assert.NotNull(await host.ErrorAsync(new Tremove(host.Tag, 4)));
        Unchanged();
    }

    // The export's own files are not the host's to make, remove, rename or fill: a file made in one
    // of its directories, or a status written without end, would be held in fog's memory.
    [Theory]
    [InlineData("dev", "cons")]
    [InlineData("fd", "11")]
    [InlineData("env", "rstatus")]
    [InlineData("mnt", "cpunote")]
    public async Task TheExportsOwnFilesAreFixed(string directory, string file)
    {
        await using Host host = await ServeAsync();
        await host.WalkAsync(Root, 2, directory);
        Assert.NotNull(await host.ErrorAsync(new Tcreate(host.Tag, 2, "made", 0b110_110_110, NinePConstants.OWRITE)));
        await host.WalkAsync(Root, 3, directory, file);
        Assert.NotNull(await host.ErrorAsync(new Twstat(host.Tag, 3, Rename("renamed"))));
        Assert.NotNull(await host.ErrorAsync(new Tremove(host.Tag, 3)));
        Assert.Equal(2, (await host.WalkAsync(Root, 4, directory, file)).Length);
        await host.WalkAsync(Root, 5, "env", "rstatus");
        await host.OpenAsync(5, NinePConstants.OWRITE);
        Assert.NotNull(await host.ErrorAsync(new Twrite(host.Tag, 5, 1UL << 40, "x"u8.ToArray())));
        Assert.NotNull(await host.ErrorAsync(new Twrite(host.Tag, 5, 4097, new byte[4096])));
        Assert.Null(await host.ErrorAsync(new Twrite(host.Tag, 5, 0, "status"u8.ToArray())));
    }

    // rfailed is the one the server function removes, as stock rcpu's does.
    [Fact]
    public async Task RfailedIsRemoved()
    {
        await using Host host = await ServeAsync();
        await host.WalkAsync(Root, 2, "env", "rfailed");
        Assert.Null(await host.ErrorAsync(new Tremove(host.Tag, 2)));
        Assert.Single(await host.WalkAsync(Root, 3, "env", "rfailed"));
    }

    // A link in the directory is not seeded, so the host cannot follow it out: neither a link to the
    // secret nor one to the directory above.
    [Fact]
    public async Task ALinkInTheDirectoryIsNotSeeded()
    {
        File.CreateSymbolicLink(Path.Combine(local, "secret"), Path.Combine(above, "secret.txt"));
        System.IO.Directory.CreateSymbolicLink(Path.Combine(local, "up"), above);
        await using Host host = await ServeAsync();
        Assert.Empty(await host.WalkAsync(Fork, 2, "secret"));
        Assert.Empty(await host.WalkAsync(Fork, 3, "up"));
        Assert.Equal(["inside.txt"], await host.NamesAsync(Fork));
    }

    // A read asking for all it can, or from past 2^63, is answered within the message size.
    [Theory]
    [InlineData(0UL, uint.MaxValue, "seeded")]
    [InlineData(1UL << 63, uint.MaxValue, "")]
    [InlineData(ulong.MaxValue, 1, "")]
    [InlineData(3UL, uint.MaxValue, "ded")]
    public async Task AReadIsBoundedByTheFileAndTheMessageSize(ulong offset, uint count, string expected)
    {
        await using Host host = await ServeAsync();
        await host.WalkAsync(Fork, 2, "inside.txt");
        await host.OpenAsync(2, NinePConstants.OREAD);
        byte[] reply = await host.CallAsync(new Tread(host.Tag, 2, offset, count));
        Assert.Equal((byte)MessageTypes.Rread, reply[4]);
        Assert.True(reply.Length <= MessageSize);
        Assert.Equal(expected, Encoding.UTF8.GetString(new Rread(reply).Data.Span));
    }

    // An open that truncates empties the fork's file, as gefs's does; truncating the export's own
    // rstatus empties no file of the fork, though their qids count from 1 alike.
    [Fact]
    public async Task AnOpenThatTruncatesEmptiesOnlyTheFileItOpens()
    {
        await using Host host = await ServeAsync();
        await host.WalkAsync(Root, 2, "env", "rstatus");
        await host.OpenAsync(2, NinePConstants.OWRITE | NinePConstants.OTRUNC);
        await host.WalkAsync(Fork, 3, "inside.txt");
        Assert.Equal("seeded", await host.ReadAllAsync(3));
        await host.WalkAsync(Fork, 4, "inside.txt");
        await host.OpenAsync(4, NinePConstants.OWRITE | NinePConstants.OTRUNC);
        await host.WalkAsync(Fork, 5, "inside.txt");
        Assert.Equal(string.Empty, await host.ReadAllAsync(5));
        Unchanged();
    }

    // fids past 2^31, as export_hostile_test's, are fids like any other.
    [Theory]
    [InlineData(0x80000000U)]
    [InlineData(0xFFFFFFFEU)]
    public async Task AFidPast2To31IsAFid(uint fid)
    {
        await using Host host = await ServeAsync();
        Assert.Single(await host.WalkAsync(Fork, fid, "inside.txt"));
        Assert.Equal("seeded", await host.ReadAllAsync(fid));
        Assert.Null(await host.ErrorAsync(new Tclunk(host.Tag, fid)));
        Assert.Single(await host.WalkAsync(Fork, fid, "inside.txt"));
    }

    // Requests sent together, as export_hostile_test sends them, are each answered, and the
    // connection serves after them.
    [Fact]
    public async Task RequestsSentTogetherAreEachAnswered()
    {
        await using Host host = await ServeAsync();
        await host.WalkAsync(Fork, 2, "inside.txt");
        await host.OpenAsync(2, NinePConstants.OREAD);
        ISerializable[] together = [.. Enumerable.Range(0, 8).Select(i => (ISerializable)new Tread((ushort)(100 + i), 2, 0, 64))];
        await host.SendAsync(together);
        var tags = new HashSet<ushort>();
        for (int i = 0; i < together.Length; i++)
        {
            byte[] reply = await host.ReplyAsync();
            Assert.Equal((byte)MessageTypes.Rread, reply[4]);
            Assert.True(tags.Add(BinaryPrimitives.ReadUInt16LittleEndian(reply.AsSpan(5))));
        }

        Assert.Equal(["inside.txt"], await host.NamesAsync(Fork));
    }

    // Copying back goes only where the seed came from: a link the machine has on the way, made
    // while the session ran, is not followed, and nothing is written past it.
    [Fact]
    public async Task CopyingBackFollowsNoLinkOnTheWay()
    {
        Fork fork = await scratch.ForkAsync(local);
        ResourceHandle made = await MakeAsync(fork, fork.Fs.Root, "out", directory: true);
        await WriteAsync(fork, await MakeAsync(fork, made, "x", directory: false), "over the link");
        string elsewhere = System.IO.Directory.CreateDirectory(Path.Combine(above, "elsewhere")).FullName;
        System.IO.Directory.CreateSymbolicLink(Path.Combine(local, "out"), elsewhere);
        List<ScratchChange> changes = await ScratchChanges.FindAsync(fork, CancellationToken.None);
        Assert.Equal(["a out/", "a out/x"], changes.Select(Line));
        var (copied, refused) = await ScratchChanges.CopyAsync(fork, changes, local, CancellationToken.None);
        Assert.Empty(copied);
        Assert.Equal(2, refused.Count);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(elsewhere));
    }

    // A file the machine changed while the session ran is not copied over, nor removed; the others
    // are copied, made and removed as the session left them.
    [Fact]
    public async Task CopyingBackKeepsWhatTheMachineChanged()
    {
        File.WriteAllText(Path.Combine(local, "mine.txt"), "seeded too");
        File.WriteAllText(Path.Combine(local, "gone.txt"), "removed by the host");
        Fork fork = await scratch.ForkAsync(local);
        await WriteAsync(fork, (await fork.Fs.WalkAsync(fork.Fs.Root, "inside.txt", CancellationToken.None))!, "changed by the host");
        await WriteAsync(fork, (await fork.Fs.WalkAsync(fork.Fs.Root, "mine.txt", CancellationToken.None))!, "changed by the host");
        await fork.Fs.RemoveAsync((await fork.Fs.WalkAsync(fork.Fs.Root, "gone.txt", CancellationToken.None))!, null, fork.Context(), CancellationToken.None);
        await WriteAsync(fork, await MakeAsync(fork, fork.Fs.Root, "new.txt", directory: false), "made by the host");
        File.WriteAllText(Path.Combine(local, "mine.txt"), "changed on the machine");

        List<ScratchChange> changes = await ScratchChanges.FindAsync(fork, CancellationToken.None);
        Assert.Equal(["d gone.txt", "m inside.txt", "m mine.txt", "a new.txt"], changes.Select(Line).Order(StringComparer.Ordinal).OrderBy(l => l[0] == 'a'));
        var (copied, refused) = await ScratchChanges.CopyAsync(fork, changes, local, CancellationToken.None);
        Assert.Equal(["m mine.txt"], refused.Select(r => Line(r.Change)));
        Assert.Equal("changed by the host", File.ReadAllText(Path.Combine(local, "inside.txt")));
        Assert.Equal("changed on the machine", File.ReadAllText(Path.Combine(local, "mine.txt")));
        Assert.Equal("made by the host", File.ReadAllText(Path.Combine(local, "new.txt")));
        Assert.False(File.Exists(Path.Combine(local, "gone.txt")));
        Assert.Equal("the machine's", File.ReadAllText(Path.Combine(above, "secret.txt")));
    }

    // A path the fork gives is the machine's only when every name in it is a plain name.
    [Theory]
    [InlineData("a", true)]
    [InlineData("a/b", true)]
    [InlineData("..", false)]
    [InlineData("a/..", false)]
    [InlineData("a/../../secret.txt", false)]
    [InlineData(".", false)]
    [InlineData("", false)]
    [InlineData("a//b", false)]
    [InlineData("nul\0name", false)]
    public void APathIsTheMachinesOnlyWhenItsNamesArePlain(string path, bool plain)
        => Assert.Equal(plain ? Path.Combine(local, path) : null, ScratchChanges.Target(local, path));

    // Names Windows would read as another file, or as a drive's: plain names on a machine that is not.
    [Theory]
    [InlineData("C:")]
    [InlineData("a:stream")]
    [InlineData("..\\secret.txt")]
    [InlineData("trailing.")]
    [InlineData("trailing ")]
    public void ANameWindowsReadsOtherwiseIsNotWindowsTarget(string name)
    {
        Assert.Null(ScratchChanges.Target(local, name, windows: true));
        Assert.Equal(Path.Combine(local, name), ScratchChanges.Target(local, name, windows: false));
    }

    // A link to the directory itself, or one of the machine's names on the way, is not followed.
    [Fact]
    public void ALinkOnTheWayIsNoTarget()
    {
        System.IO.Directory.CreateSymbolicLink(Path.Combine(local, "up"), above);
        File.CreateSymbolicLink(Path.Combine(local, "secret"), Path.Combine(above, "secret.txt"));
        Assert.Null(ScratchChanges.Target(local, "up/secret.txt"));
        Assert.Null(ScratchChanges.Target(local, "secret"));
        Assert.Null(ScratchChanges.Target(local, "up"));
    }

    // A store fog keeps another session in is not opened twice, and a seed too large is refused
    // before anything is copied.
    [Fact]
    public async Task TheStoreIsOneSessionsAtATime()
    {
        _ = scratch.Store;
        Assert.ThrowsAny<IOException>(() => Scratch.Open(scratch.Path, "glenda", TimeProvider.System));
        Fork first = await scratch.ForkAsync(local);
        Assert.Equal("rcpu.1", first.Label);
        Fork second = await scratch.ForkAsync();
        Assert.Equal("rcpu.2", second.Label);
        Assert.Null(second.Seed);
        Assert.Empty(await second.Fs.ReadDirectoryAsync(second.Fs.Root, CancellationToken.None));
    }

    private static string Line(ScratchChange c) => $"{c.Kind} {c.Path}{(c.IsDirectory ? "/" : string.Empty)}";

    // A wstat that changes nothing but the name.
    private static Stat Rename(string name)
        => new(0, ushort.MaxValue, uint.MaxValue, new Qid((QidType)byte.MaxValue, uint.MaxValue, ulong.MaxValue), uint.MaxValue, uint.MaxValue, uint.MaxValue, ulong.MaxValue, name, string.Empty, string.Empty, string.Empty);

    private static async Task<ResourceHandle> MakeAsync(Fork fork, ResourceHandle into, string name, bool directory)
    {
        ResourceOpenHandle open = await fork.Fs.CreateAndOpenAsync(into, name, directory ? 0x80000000 | 0b111_111_101 : 0b110_110_110, directory ? NinePConstants.OREAD : NinePConstants.OWRITE, fork.Context(), CancellationToken.None);
        await fork.Fs.ClunkAsync(open, fork.Context(), CancellationToken.None);
        return open.Resource;
    }

    private static async Task WriteAsync(Fork fork, ResourceHandle file, string text)
    {
        ResourceOpenHandle open = await fork.Fs.OpenAsync(file, NinePConstants.OWRITE | NinePConstants.OTRUNC, fork.Context(), CancellationToken.None);
        await fork.Fs.WriteAsync(open, 0, Encoding.UTF8.GetBytes(text), fork.Context(), CancellationToken.None);
        await fork.Fs.ClunkAsync(open, fork.Context(), CancellationToken.None);
    }

    private static Local Machine(string directory) => new()
    {
        Input = Stream.Null,
        Output = Stream.Null,
        Error = Stream.Null,
        Directory = directory,
        Environment = _ => null,
        LoginName = "glenda",
        ReadPassword = (_, _) => ValueTask.FromResult<string?>(null),
        ReadConsole = _ => ValueTask.FromResult<string?>(null),
        WriteConsole = (_, _) => ValueTask.CompletedTask,
        Scratch = "unused",
    };

    // The machine's files as the case began: the secret above, the seed's one file, and nothing new.
    private void Unchanged()
    {
        Assert.Equal("the machine's", File.ReadAllText(Path.Combine(above, "secret.txt")));
        Assert.Equal("seeded", File.ReadAllText(Path.Combine(local, "inside.txt")));
        Assert.Equal(["local", "secret.txt"], System.IO.Directory.EnumerateFileSystemEntries(above).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(["inside.txt"], System.IO.Directory.EnumerateFileSystemEntries(local).Select(Path.GetFileName));
    }

    // fog's export of a fork seeded from the local directory, served on a loopback call to a host
    // that has versioned it, attached fid 0 and walked fid 1 to /root.
    private async Task<Host> ServeAsync()
    {
        Fork fork = await scratch.ForkAsync(local);
        var hangup = new CancellationTokenSource();
        var export = new Export(Machine(local), fork, hangup.Token);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        TcpClient call = await listener.AcceptTcpClientAsync();
        listener.Stop();
        Task served = new NinePConnectionProcessor(NullLogger.Instance, export).ProcessStreamAsync(call.GetStream(), null, new NinePConnectionProcessor.ClientSession(), hangup.Token);
        var host = new Host(client, call, served, hangup);
        Assert.Equal((byte)MessageTypes.Rversion, (await host.CallAsync(new Tversion(NinePConstants.NoTag, MessageSize, "9P2000")))[4]);
        Assert.Null(await host.ErrorAsync(new Tattach(host.Tag, Root, NinePConstants.NoFid, "glenda", string.Empty)));
        Assert.Single(await host.WalkAsync(Root, Fork, "root"));
        return host;
    }

    // The hostile cpu server's end of the call.
    private sealed class Host(TcpClient client, TcpClient call, Task served, CancellationTokenSource hangup) : IAsyncDisposable
    {
        private readonly NetworkStream stream = client.GetStream();
        private ushort tag;

        public ushort Tag => ++tag;

        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await hangup.CancelAsync();
            await Task.WhenAny(served, Task.Delay(TimeSpan.FromSeconds(10)));
            call.Dispose();
            hangup.Dispose();
        }

        public async Task SendAsync(params ISerializable[] messages)
        {
            byte[] bytes = new byte[messages.Sum(m => m.Size)];
            int at = 0;
            foreach (ISerializable m in messages)
            {
                m.WriteTo(bytes.AsSpan(at));
                at += (int)m.Size;
            }

            await stream.WriteAsync(bytes);
        }

        public async Task<byte[]> ReplyAsync()
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            byte[] size = new byte[4];
            await stream.ReadExactlyAsync(size, deadline.Token);
            byte[] reply = new byte[BinaryPrimitives.ReadUInt32LittleEndian(size)];
            Assert.InRange(reply.Length, NinePConstants.HeaderSize, (int)MessageSize);
            size.CopyTo(reply, 0);
            await stream.ReadExactlyAsync(reply.AsMemory(4), deadline.Token);
            return reply;
        }

        public async Task<byte[]> CallAsync(ISerializable message)
        {
            await SendAsync(message);
            return await ReplyAsync();
        }

        // The error a request was answered with, or null when it was not refused.
        public async Task<string?> ErrorAsync(ISerializable message)
        {
            byte[] reply = await CallAsync(message);
            return reply[4] == (byte)MessageTypes.Rerror ? new Rerror(reply).Ename : null;
        }

        public async Task<Qid[]> WalkAsync(uint fid, uint newFid, params string[] names)
        {
            byte[] reply = await CallAsync(new Twalk(Tag, fid, newFid, names));
            return reply[4] == (byte)MessageTypes.Rwalk ? new Rwalk(reply).Wqid : [];
        }

        public async Task<uint> CloneAsync(uint fid, uint newFid)
        {
            Assert.Empty(await WalkAsync(fid, newFid));
            return newFid;
        }

        public async Task OpenAsync(uint fid, byte mode) => Assert.Null(await ErrorAsync(new Topen(Tag, fid, mode)));

        public async Task<string> ReadAllAsync(uint fid)
        {
            await OpenAsync(fid, NinePConstants.OREAD);
            return Encoding.UTF8.GetString(new Rread(await CallAsync(new Tread(Tag, fid, 0, MessageSize - 24))).Data.Span);
        }

        // The names a directory's read gives, each stat's name.
        public async Task<string[]> NamesAsync(uint directory)
        {
            const uint Listing = 0x7FFF0000;
            Assert.Empty(await WalkAsync(directory, Listing));
            await OpenAsync(Listing, NinePConstants.OREAD);
            byte[] data = new Rread(await CallAsync(new Tread(Tag, Listing, 0, MessageSize - 24))).Data.ToArray();
            Assert.Null(await ErrorAsync(new Tclunk(Tag, Listing)));
            var names = new List<string>();
            for (int at = 0; at < data.Length;)
            {
                names.Add(new Stat(data, ref at).Name);
            }

            return [.. names];
        }
    }
}
