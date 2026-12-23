using NinePSharp.Constants;
using NinePSharp.Fog.Kernel.Tests.Support;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

// The mount driver's tree over a scripted server: the fids it walks, keeps, clunks and lets go.
public sealed class MountTreeTests : IAsyncDisposable
{
    private readonly ScriptedServer server = new();

    [Fact]
    public async Task RemovingAnOpenFileRemovesItThroughTheFidItIsOpenOn()
    {
        MountTree tree = await AttachAsync();
        ResourceHandle file = await WalkAsync(tree, "notes");
        ResourceOpenHandle open = await Bounded(tree.OpenAsync(file, NinePConstants.OREAD, default));
        uint openFid = new Topen(server.Of(MessageTypes.Topen).Last()).Fid;

        await Bounded(tree.RemoveAsync(file, open, default));

        Assert.Equal(openFid, new Tremove(server.Of(MessageTypes.Tremove).Single()).Fid);
        await Assert.ThrowsAsync<IOException>(() => tree.ReadAsync(open, 0, 1, default));
    }

    // namec opens the fid its walk made: each open of a file is a fid walked to it by name, never a
    // clone of the file's own, so a server keeping what each walk began, as llm9p's ask does, sees
    // two opens apart. The root, which no name reaches, is opened through a clone of its fid.
    [Fact]
    public async Task EachOpenOfAFileSpeaksThroughAFidAWalkToItsNameMade()
    {
        MountTree tree = await AttachAsync();
        ResourceHandle file = await WalkAsync(tree, "notes");
        ResourceOpenHandle first = await Bounded(tree.OpenAsync(file, NinePConstants.OREAD, default));
        ResourceOpenHandle second = await Bounded(tree.OpenAsync(file, NinePConstants.OREAD, default));
        ResourceOpenHandle root = await Bounded(tree.OpenAsync(tree.Root, NinePConstants.OREAD, default));

        Twalk[] walks = [.. server.Of(MessageTypes.Twalk).Select(message => new Twalk(message))];
        uint[] opened = [.. server.Of(MessageTypes.Topen).Select(message => new Topen(message).Fid)];
        Assert.Equal(3, opened.Length);
        Assert.Equal(["notes"], walks.Single(walk => walk.NewFid == opened[0]).Wname);
        Assert.Equal(["notes"], walks.Single(walk => walk.NewFid == opened[1]).Wname);
        Assert.NotEqual(opened[0], opened[1]);
        Twalk clone = walks.Single(walk => walk.NewFid == opened[2]);
        Assert.Equal((tree.RootFid, 0), (clone.Fid, clone.Wname.Length));
        foreach (ResourceOpenHandle open in (ResourceOpenHandle[])[first, second, root])
        {
            await Bounded(tree.ClunkAsync(open));
        }
    }

    [Fact]
    public async Task RemovingTheRootRemovesAClonedFidAndForgetsNothing()
    {
        MountTree tree = await AttachAsync();

        await Bounded(tree.RemoveAsync(tree.Root, null, default));

        Assert.NotEqual(tree.RootFid, new Tremove(server.Of(MessageTypes.Tremove).Single()).Fid);
    }

    [Fact]
    public async Task ACreatedFileIsWalkedToByItsName()
    {
        MountTree tree = await AttachAsync();
        ResourceOpenHandle created = await Bounded(tree.CreateAsync(tree.Root, "new", 0b110_100_100, NinePConstants.ORDWR, default));
        await Bounded(tree.ClunkAsync(created));

        Assert.Equal("new", (await Bounded(tree.StatAsync(created.Resource, default))).Name);
    }

    [Fact]
    public async Task ACreateTheServerRefusesClunksTheFidItCloned()
    {
        server.RefuseCreates = true;
        MountTree tree = await AttachAsync();

        await Assert.ThrowsAsync<MountErrorException>(() => tree.CreateAsync(tree.Root, "new", 0b110_100_100, NinePConstants.ORDWR, default).WaitAsync(KernelDriver.Bound));

        Assert.Equal([new Tcreate(server.Of(MessageTypes.Tcreate).Single()).Fid], server.Clunked);
    }

    [Fact]
    public async Task AReadAsksForWhatIsLeftInPiecesOfTheIounit()
    {
        server.IoUnit = 4;
        MountTree tree = await AttachAsync();
        ResourceOpenHandle open = await Bounded(tree.OpenAsync(await WalkAsync(tree, "notes"), NinePConstants.OREAD, default));
        ReadOnlyMemory<byte> read = await Bounded(tree.ReadAsync(open, 0, 10, default));

        Assert.Equal(ScriptedServer.Data, read.ToArray());
        Assert.Equal([4u, 4u, 2u], server.Of(MessageTypes.Tread).Select(message => new Tread(message).Count));
    }

    [Fact]
    public async Task AReadOrWriteOfNothingIsStillAskedOfTheServer()
    {
        MountTree tree = await AttachAsync();
        ResourceOpenHandle open = await Bounded(tree.OpenAsync(await WalkAsync(tree, "notes"), NinePConstants.ORDWR, default));

        Assert.True((await Bounded(tree.ReadAsync(open, 0, 0, default))).IsEmpty);
        Assert.Equal(0u, await Bounded(tree.WriteAsync(open, 0, ReadOnlyMemory<byte>.Empty, default)));
        Assert.Equal(0u, new Tread(server.Of(MessageTypes.Tread).Single()).Count);
        Assert.Equal(0u, new Twrite(server.Of(MessageTypes.Twrite).Single()).Count);
    }

    [Fact]
    public async Task ClosingAFileTwiceClunksItOnce()
    {
        MountTree tree = await AttachAsync();
        ResourceOpenHandle open = await Bounded(tree.OpenAsync(await WalkAsync(tree, "notes"), NinePConstants.OREAD, default));
        await Bounded(tree.ClunkAsync(open));
        await Bounded(tree.ClunkAsync(open));

        Assert.Single(server.Clunked);
    }

    [Fact]
    public async Task AFileTheTreeNeverSawDoesNotExist()
    {
        MountTree tree = await AttachAsync();

        Assert.Equal(Errors.NotExist, (await Assert.ThrowsAsync<IOException>(() => tree.StatAsync(tree.Handle(new Qid(QidType.QTFILE, 0, 99)), default))).Message);
    }

    [Fact]
    public async Task AFileWalkedToAgainAsAnotherIsClunkedAndDoesNotExist()
    {
        MountTree tree = await AttachAsync();
        ResourceHandle a = (await Bounded(tree.ReadDirectoryAsync(tree.Root, default))).Single(entry => entry.Name == "a").Handle;
        server.Paths["a"] = 9;
        int clunks = server.Clunked.Count();

        Assert.Equal(Errors.NotExist, (await Assert.ThrowsAsync<IOException>(() => tree.StatAsync(a, default))).Message);
        Assert.Equal(new Twalk(server.Of(MessageTypes.Twalk).Last()).NewFid, server.Clunked.Skip(clunks).Single());
    }

    [Fact]
    public async Task AFidWalkedForAListedFileIsLetGoOnceAnotherIsUsedMoreLately()
    {
        MountTree tree = await AttachAsync(bound: 1);
        IReadOnlyList<ResourceDirectoryEntry> entries = await Bounded(tree.ReadDirectoryAsync(tree.Root, default));
        await Bounded(tree.StatAsync(entries.Single(entry => entry.Name == "a").Handle, default));
        uint a = new Twalk(server.Of(MessageTypes.Twalk).Last()).NewFid;
        await Bounded(tree.StatAsync(entries.Single(entry => entry.Name == "b").Handle, default));

        Assert.Contains(a, server.Clunked);
    }

    [Fact]
    public async Task AFileForgottenWhileInUseKeepsItsFidUntilTheUseEnds()
    {
        MountTree tree = await AttachAsync();
        ResourceHandle a = await WalkAsync(tree, "a");
        uint fid = new Twalk(server.Of(MessageTypes.Twalk).Last()).NewFid;
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.HoldStats = hold.Task;
        Task<ResourceStat> stat = tree.StatAsync(a, default);
        await server.StatHeld.Task.WaitAsync(KernelDriver.Bound);
        server.HoldStats = null;
        await Bounded(tree.RemoveAsync(a, null, default));

        Assert.DoesNotContain(fid, server.Clunked);
        hold.SetResult();
        await Bounded(stat);
        Assert.Contains(fid, server.Clunked);
    }

    [Fact]
    public async Task AForgottenFileLeavesNoTraceForTheFidsLetGoLater()
    {
        MountTree tree = await AttachAsync(bound: 1);
        ResourceHandle a = await WalkAsync(tree, "a");
        await Bounded(tree.RemoveAsync(a, null, default));
        await WalkAsync(tree, "b");
        uint b = new Twalk(server.Of(MessageTypes.Twalk).Last()).NewFid;
        await WalkAsync(tree, "c");

        Assert.Contains(b, server.Clunked);
    }

    [Fact]
    public async Task AnAuthenticationsTreeIsLetGoWithoutClunkingTheFidItsChannelClunked()
    {
        (MountTree tree, ResourceOpenHandle channel) = await Bounded(MountTree.AuthAsync(await ConnectAsync(), "#M0", "glenda", "main"));
        await Bounded(tree.ClunkAsync(channel));
        await Bounded(tree.CloseAsync());

        Assert.Equal([tree.RootFid], server.Clunked);
    }

    // The mounts are collected over a list of the processes taken before the walk, which a process
    // may leave, its namespace terminated, while the walk goes on. A process whose namespace has
    // gone holds nothing: asked, it answers no rather than throwing into the process collecting,
    // which under load was a session's rc doing a cd.
    [Fact]
    public async Task AProcessWhoseNamespaceHasGoneHoldsNoMount()
    {
        MountTree tree = await AttachAsync();
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var release = new TaskCompletionSource();
        long pid = init.Fork(RforkFlags.Proc, _ => release.Task);
        Process child = init.Kernel.Processes[pid];
        await Bounded(init.Kernel.Table.TerminateAsync(pid));

        Assert.False(child.Holds(tree, []));
        release.SetResult();
    }

    public ValueTask DisposeAsync() => server.DisposeAsync();

    private static Task<T> Bounded<T>(Task<T> task) => task.WaitAsync(KernelDriver.Bound);

    private static Task Bounded(Task task) => task.WaitAsync(KernelDriver.Bound);

    private static async Task<ResourceHandle> WalkAsync(MountTree tree, string name) => (await Bounded(tree.WalkAsync(tree.Root, name, default)))!;

    private async Task<MountTree> AttachAsync(int bound = 8)
        => await Bounded(MountTree.AttachAsync(await ConnectAsync(), "#M0", NinePConstants.NoFid, "glenda", string.Empty, bound));

    private async Task<MountConnection> ConnectAsync()
    {
        var connection = new MountConnection(server.Peer, server.Peer.Handle, server.Peer, () => ScriptedPeer.Context);
        await Bounded(connection.VersionAsync());
        return connection;
    }
}
