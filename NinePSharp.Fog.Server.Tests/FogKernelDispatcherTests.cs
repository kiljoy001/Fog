using System.Security.Cryptography.X509Certificates;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Server;
using NinePSharp.Messages;
using NinePSharp.Parser;
using Xunit;
using KernelProcess = NinePSharp.Fog.Kernel.Process;

namespace NinePSharp.Fog.Server.Tests;

public sealed class FogKernelDispatcherTests
{
    private const uint DMDIR = 0x80000000;

    [Fact]
    public async Task ConstructorValidatesArgumentsAndNormalizesItsRoot()
    {
        await using var fixture = await Fixture.StartAsync();
        Assert.Throws<ArgumentNullException>(() => new FogKernelDispatcher(null!, "/", fixture.Policy));
        Assert.Throws<ArgumentNullException>(() => new FogKernelDispatcher(fixture.Process, null!, fixture.Policy));
        Assert.Throws<ArgumentException>(() => new FogKernelDispatcher(fixture.Process, string.Empty, fixture.Policy));
        Assert.Throws<ArgumentNullException>(() => new FogKernelDispatcher(fixture.Process, "/", null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new FogKernelDispatcher(fixture.Process, "/", fixture.Policy, 255));
        _ = new FogKernelDispatcher(fixture.Process, "/", fixture.Policy, 256);

        var slash = new FogKernelDispatcher(fixture.Process, "/", fixture.Policy);
        await slash.DispatchAsync("s", NinePMessage.NewMsgTversion(new Tversion(1, 1024, "9P2000")), NinePDialect.NineP2000);
        _ = await slash.DispatchAsync("s", NinePMessage.NewMsgTattach(new Tattach(2, 1, NinePConstants.NoFid, "worker", "/")), NinePDialect.NineP2000);
        Assert.Equal(QidType.QTDIR, Assert.IsType<Rstat>(await slash.DispatchAsync("s", NinePMessage.NewMsgTstat(new Tstat(3, 1)), NinePDialect.NineP2000)).Stat.Qid.Type);
        Assert.IsType<Ropen>(await slash.DispatchAsync("s", NinePMessage.NewMsgTopen(new Topen(4, 1, NinePConstants.OREAD)), NinePDialect.NineP2000));
        Assert.Equal(["/"], slash.Opened);
        await slash.CloseSessionAsync("s");

        var trimmed = new FogKernelDispatcher(fixture.Process, "/tmp/kroot/", fixture.Policy);
        await trimmed.DispatchAsync("s", NinePMessage.NewMsgTversion(new Tversion(1, 1024, "9P2000")), NinePDialect.NineP2000);
        _ = await trimmed.DispatchAsync("s", NinePMessage.NewMsgTattach(new Tattach(2, 1, NinePConstants.NoFid, "worker", "/")), NinePDialect.NineP2000);
        _ = await trimmed.DispatchAsync("s", NinePMessage.NewMsgTwalk(new Twalk(3, 1, 2, ["file"])), NinePDialect.NineP2000);
        _ = await trimmed.DispatchAsync("s", NinePMessage.NewMsgTopen(new Topen(4, 2, NinePConstants.OREAD)), NinePDialect.NineP2000);
        Assert.Equal(["file"], trimmed.Opened);
        await trimmed.CloseSessionAsync("s");
    }

    [Fact]
    public async Task VersionNegotiatesSizeAndControlsReadiness()
    {
        await using var fixture = await Fixture.StartAsync(maxMessageSize: 4096);
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Dispatcher.DispatchAsync(string.Empty, NinePMessage.NewMsgTstat(new Tstat(1, 1)), NinePDialect.NineP2000));
        await Assert.ThrowsAsync<ArgumentNullException>(() => fixture.Dispatcher.DispatchAsync("s", null!, NinePDialect.NineP2000));

        Rerror before = Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(7, 1)), "s"));
        Assert.Equal((7, "not-ready"), (before.Tag, before.Ename));
        Rerror noPayload = Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgRflush(new Rflush(8)), "s"));
        Assert.Equal((NinePConstants.NoTag, "not-ready"), (noPayload.Tag, noPayload.Ename));

        Rerror small = Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(10, 255, "9P2000")), "s"));
        Assert.Equal((10, "invalid-request"), (small.Tag, small.Ename));
        Rerror smallClamp = Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(11, 0, "9P2000")), "s"));
        Assert.Equal("invalid-request", smallClamp.Ename);

        Rversion boundary = Assert.IsType<Rversion>(await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(120, 256, "9P2000")), "s"));
        Assert.Equal((256u, "9P2000"), (boundary.MSize, boundary.Version));
        Rversion max = Assert.IsType<Rversion>(await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(12, 65536, "9P2000")), "s"));
        Assert.Equal((4096u, "9P2000"), (max.MSize, max.Version));
        Rversion low = Assert.IsType<Rversion>(await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(13, 1024, "9P2000.next")), "s"));
        Assert.Equal((1024u, "9P2000"), (low.MSize, low.Version));

        Rversion bad = Assert.IsType<Rversion>(await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(14, 1024, "9P2001")), "s"));
        Assert.Equal((1024u, "unknown"), (bad.MSize, bad.Version));
        Assert.Equal("not-ready", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(15, 1)), "s")).Ename);

        _ = await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(16, 2048, "9P2000")), "s");
        Assert.IsType<Rattach>(await fixture.Send(NinePMessage.NewMsgTattach(new Tattach(17, 1, NinePConstants.NoFid, "worker", "root")), "s"));
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(18, 1, 2, ["file"])), "s"));
        Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(19, 2, NinePConstants.OREAD)), "s"));
        Assert.IsType<Rstat>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(20, 1)), "s"));
        int openedBeforeReset = await fixture.OpenDescriptorsAsync();
        _ = await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(21, 1024, "9P2000")), "s");
        Assert.Equal(openedBeforeReset - 1, await fixture.OpenDescriptorsAsync());
        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(22, 2)), "s")).Ename);
        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(23, 1)), "s")).Ename);
    }

    [Fact]
    public async Task CloseSessionIsIdempotentAndClosesOpenFids()
    {
        await using var fixture = await Fixture.StartAsync();
        await fixture.CloseSessionAsync("missing");
        await fixture.InitializeAsync("s");
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(10, 1, 2, ["file"])), "s"));
        Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(11, 2, NinePConstants.OREAD)), "s"));
        int open = await fixture.OpenDescriptorsAsync();
        await fixture.Dispatcher.CloseSessionAsync("s").WaitAsync(Bounded.Wait);
        Assert.Equal(open - 1, await fixture.OpenDescriptorsAsync());
        Assert.Equal("not-ready", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(12, 1)), "s")).Ename);
        await fixture.CloseSessionAsync("s");
    }

    [Fact]
    public async Task PolicyChecksApplyToEverythingButAttachAndMapExceptionsToRerror()
    {
        await using var fixture = await Fixture.StartAsync();
        await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(1, 4096, "9P2000")), "s");
        fixture.Policy.CheckFailure = new InvalidOperationException("check failed");
        Assert.Equal("check failed", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(2, 1)), "s")).Ename);
        int beforeAttach = fixture.Policy.Checks;
        Assert.IsType<Rattach>(await fixture.Send(NinePMessage.NewMsgTattach(new Tattach(3, 1, NinePConstants.NoFid, "worker", "root")), "s"));
        Assert.Equal(beforeAttach, fixture.Policy.Checks);
        Assert.Equal(("worker", "root"), (fixture.Policy.LastUname, fixture.Policy.LastAname));

        fixture.Policy.CheckFailure = null;
        Assert.IsType<Rstat>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(4, 1)), "s"));
        Assert.Equal(beforeAttach + 1, fixture.Policy.Checks);

        fixture.Policy.CheckFailure = new FogException("denied");
        Assert.Equal(("denied", (ushort)5), Value(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(5, 1)), "s")));
        fixture.Policy.CheckFailure = new SyscallException("bad fd");
        Assert.Equal(("bad fd", (ushort)6), Value(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(6, 1)), "s")));
        fixture.Policy.CheckFailure = new InvalidOperationException("boom");
        Assert.Equal(("boom", (ushort)7), Value(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(7, 1)), "s")));
        Rerror noTag = Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgRflush(new Rflush(8)), "s"));
        Assert.Equal((NinePConstants.NoTag, "boom"), (noTag.Tag, noTag.Ename));

        fixture.Policy.CheckFailure = null;
        Assert.Equal("unsupported 9P message", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgRflush(new Rflush(9)), "s")).Ename);
        Assert.Equal("authentication not required", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTauth(new Tauth(10, 1, "worker", "root")), "s")).Ename);
        Assert.Equal((ushort)11, Assert.IsType<Rflush>(await fixture.Send(NinePMessage.NewMsgTflush(new Tflush(11, 99)), "s")).Tag);
    }

    [Fact]
    public async Task AttachWalkAndChildRulesAreEnforced()
    {
        await using var fixture = await Fixture.StartAsync();
        await fixture.Send(NinePMessage.NewMsgTversion(new Tversion(1, 4096, "9P2000")), "s");
        Assert.Equal("busy", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTattach(new Tattach(2, 1, 1, "worker", "root")), "s")).Ename);
        Assert.Equal("busy", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTattach(new Tattach(3, NinePConstants.NoFid, NinePConstants.NoFid, "worker", "root")), "s")).Ename);
        Assert.IsType<Rattach>(await fixture.Send(NinePMessage.NewMsgTattach(new Tattach(4, 1, NinePConstants.NoFid, "worker", "root")), "s"));
        Assert.Equal("busy", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTattach(new Tattach(5, 1, NinePConstants.NoFid, "worker", "root")), "s")).Ename);

        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(6, 99, 2, ["file"])), "s")).Ename);
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(7, 1, 2, ["file"])), "s"));
        Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(8, 2, NinePConstants.OREAD)), "s"));
        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(9, 2, 3, ["child"])), "s")).Ename);
        Assert.Equal("busy", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(10, 1, 2, ["file"])), "s")).Ename);

        Rwalk dot = Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(11, 1, 3, [".", "..", "file"])), "s"));
        Assert.Equal(3, dot.Wqid.Length);
        Rwalk missing = Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(12, 1, 4, ["sub", "nope", "file"])), "s"));
        Assert.Single(missing.Wqid);
        Assert.IsType<Rstat>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(13, 3)), "s"));
        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(14, 4)), "s")).Ename);
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(15, 3, 5, ["..", "sub"])), "s"));
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(16, 5, 6, ["..", "..", ".."])), "s"));
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(17, 1, 7, ["."])), "s"));
        Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(18, 7, NinePConstants.OREAD)), "s"));
        Assert.Contains("/", fixture.Dispatcher.Opened);
    }

    [Fact]
    public async Task OpenReadWriteAndDirectoryBranchesWork()
    {
        await using var fixture = await Fixture.StartAsync(maxMessageSize: 256);
        await fixture.InitializeAsync("s");
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(1, 1, 2, ["file"])), "s"));
        Assert.Equal("busy", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(2, 99, NinePConstants.OREAD)), "s")).Ename);
        int before = await fixture.OpenDescriptorsAsync();
        Ropen opened = Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(3, 2, NinePConstants.ORDWR)), "s"));
        Assert.Equal(232u, opened.Iounit);
        Assert.Equal(before + 1, await fixture.OpenDescriptorsAsync());
        Assert.Equal("busy", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(4, 2, NinePConstants.OREAD)), "s")).Ename);

        Rread read = Assert.IsType<Rread>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(5, 2, 0, 999)), "s"));
        Assert.Equal(11, read.Data.Length);
        Assert.Equal("hello", Encoding.ASCII.GetString(read.Data.Span[..5]));
        Assert.Equal("llo", Encoding.ASCII.GetString(Assert.IsType<Rread>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(6, 2, 2, 3)), "s")).Data.Span));
        Assert.True(Assert.IsType<Rread>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(7, 2, 10000, 3)), "s")).Data.IsEmpty);

        Rwrite write = Assert.IsType<Rwrite>(await fixture.Send(NinePMessage.NewMsgTwrite(new Twrite(8, 2, 0, "HELLO"u8.ToArray())), "s"));
        Assert.Equal(5u, write.Count);
        Assert.Equal("HELLO world", Encoding.ASCII.GetString(await fixture.BytesAsync("/tmp/kroot/file")));
        Assert.Equal(1u, Assert.IsType<Rwrite>(await fixture.Send(NinePMessage.NewMsgTwrite(new Twrite(8, 2, 11, "!"u8.ToArray())), "s")).Count);
        Assert.Equal("not-open", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTwrite(new Twrite(9, 3, 0, new byte[] { 1 })), "s")).Ename);

        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(10, 1, 4, ["sub"])), "s"));
        Ropen dir = Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(11, 4, NinePConstants.OREAD)), "s"));
        Assert.Equal(QidType.QTDIR, dir.Qid.Type);
        Assert.Equal("not-open", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTwrite(new Twrite(12, 4, 0, new byte[] { 1 })), "s")).Ename);
        Assert.Equal("not-open", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(13, 1, 0, 10)), "s")).Ename);
        Assert.Equal("not-open", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(14, 99, 0, 10)), "s")).Ename);

        await fixture.CreateAsync("/tmp/kroot/sub/one", []);
        byte[] first = Assert.IsType<Rread>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(15, 4, 0, 999)), "s")).Data.ToArray();
        Assert.NotEmpty(first);
        var directoryNames = new List<string>();
        for (int position = 0; position < first.Length;)
        {
            directoryNames.Add(new Stat(first, ref position).Name);
        }

        Assert.Contains("one", directoryNames);
        await fixture.CreateAsync("/tmp/kroot/sub/added", []);
        byte[] second = Assert.IsType<Rread>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(16, 4, 0, 999)), "s")).Data.ToArray();
        Assert.Equal(first, second);
        Assert.Equal(first[5..15], Assert.IsType<Rread>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(17, 4, 5, 10)), "s")).Data.ToArray());
        Assert.True(Assert.IsType<Rread>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(18, 4, ulong.MaxValue, 10)), "s")).Data.IsEmpty);
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(19, 1, 5, ["big"])), "s"));
        Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(20, 5, NinePConstants.OREAD)), "s"));
        Assert.Equal(245, Assert.IsType<Rread>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(21, 5, 0, 999)), "s")).Data.Length);
        Assert.Equal(10, Assert.IsType<Rread>(await fixture.Send(NinePMessage.NewMsgTread(new Tread(22, 5, 0, 10)), "s")).Data.Length);
    }

    [Fact]
    public async Task CreateRemoveWstatClunkAndStatHandleOpenAndClosedFids()
    {
        await using var fixture = await Fixture.StartAsync(maxMessageSize: 512);
        await fixture.InitializeAsync("s");
        Assert.Equal("busy", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTcreate(new Tcreate(1, 99, "x", 0b110_100_100, NinePConstants.OWRITE)), "s")).Ename);
        Rcreate created = Assert.IsType<Rcreate>(await fixture.Send(NinePMessage.NewMsgTcreate(new Tcreate(2, 1, "new", 0b110_100_100, NinePConstants.ORDWR)), "s"));
        Assert.Equal(488u, created.Iounit);
        Assert.Equal("busy", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTcreate(new Tcreate(3, 1, "again", 0b110_100_100, NinePConstants.OWRITE)), "s")).Ename);
        Assert.IsType<Rwrite>(await fixture.Send(NinePMessage.NewMsgTwrite(new Twrite(4, 1, 0, "abc"u8.ToArray())), "s"));
        Assert.Equal("abc", Encoding.ASCII.GetString(await fixture.BytesAsync("/tmp/kroot/new")));
        Assert.Equal(["new"], fixture.Dispatcher.Opened);

        Stat stat = fixture.Stat("/tmp/kroot/new");
        var renamed = new Stat(0, stat.Type, stat.Dev, stat.Qid, stat.Mode, stat.Atime, stat.Mtime, stat.Length, "renamed", stat.Uid, stat.Gid, stat.Muid);
        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTwstat(new Twstat(5, 99, renamed)), "s")).Ename);
        Assert.IsType<Rwstat>(await fixture.Send(NinePMessage.NewMsgTwstat(new Twstat(6, 1, renamed)), "s"));
        Assert.True(await fixture.Process.StatAsync("/tmp/kroot/renamed") is { } renamedStat && renamedStat.Length == 3);

        await fixture.Process.RemoveAsync("/tmp/kroot/renamed");
        Assert.Equal(3UL, Assert.IsType<Rstat>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(7, 1)), "s")).Stat.Length);
        Assert.IsType<Rattach>(await fixture.Send(NinePMessage.NewMsgTattach(new Tattach(80, 9, NinePConstants.NoFid, "worker", "root")), "s"));
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(8, 9, 2, ["sub"])), "s"));
        Assert.IsType<Rstat>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(9, 2)), "s"));
        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTstat(new Tstat(10, 99)), "s")).Ename);

        int before = await fixture.OpenDescriptorsAsync();
        Assert.IsType<Rclunk>(await fixture.Send(NinePMessage.NewMsgTclunk(new Tclunk(11, 1)), "s"));
        Assert.Equal(before - 1, await fixture.OpenDescriptorsAsync());
        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTclunk(new Tclunk(12, 1)), "s")).Ename);
        Assert.IsType<Rclunk>(await fixture.Send(NinePMessage.NewMsgTclunk(new Tclunk(13, 2)), "s"));

        Assert.IsType<Rattach>(await fixture.Send(NinePMessage.NewMsgTattach(new Tattach(140, 20, NinePConstants.NoFid, "worker", "root")), "s"));
        Assert.IsType<Rcreate>(await fixture.Send(NinePMessage.NewMsgTcreate(new Tcreate(14, 20, "gone", 0b110_100_100, NinePConstants.OWRITE)), "s"));
        int open = await fixture.OpenDescriptorsAsync();
        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTremove(new Tremove(15, 99)), "s")).Ename);
        Assert.IsType<Rremove>(await fixture.Send(NinePMessage.NewMsgTremove(new Tremove(16, 20)), "s"));
        Assert.Equal(open - 1, await fixture.OpenDescriptorsAsync());
        await Assert.ThrowsAsync<SyscallException>(() => fixture.Process.StatAsync("/tmp/kroot/gone").AsTask());
        Assert.Equal("invalid-request", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTremove(new Tremove(17, 1)), "s")).Ename);
    }

    [Fact]
    public async Task OpenedIsSortedAndKernelErrorsBecomeRerror()
    {
        await using var fixture = await Fixture.StartAsync();
        await fixture.InitializeAsync("s");
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(1, 1, 2, ["sub"])), "s"));
        Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(2, 2, NinePConstants.OREAD)), "s"));
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(3, 1, 3, ["file"])), "s"));
        Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(4, 3, NinePConstants.OREAD)), "s"));
        Assert.Equal(["file", "sub"], fixture.Dispatcher.Opened);
        await fixture.Dispatcher.CloseSessionAsync("s");

        await fixture.InitializeAsync("s");
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(5, 1, 2, ["sub"])), "s"));
        Assert.IsType<Ropen>(await fixture.Send(NinePMessage.NewMsgTopen(new Topen(6, 2, NinePConstants.OREAD)), "s"));
        Assert.Equal("busy", Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTcreate(new Tcreate(7, 2, "bad/name", 0b110_100_100, NinePConstants.OWRITE)), "s")).Ename);
        Assert.IsType<Rwalk>(await fixture.Send(NinePMessage.NewMsgTwalk(new Twalk(8, 1, 3, ["sub"])), "s"));
        Assert.IsType<Rerror>(await fixture.Send(NinePMessage.NewMsgTcreate(new Tcreate(9, 3, "bad/name", 0b110_100_100, NinePConstants.OWRITE)), "s"));
    }

    [Fact]
    public async Task RootAndRelativePathsFollowTheDispatcherRoot()
    {
        await using var fixture = await Fixture.StartAsync();
        var slash = new FogKernelDispatcher(fixture.Process, "/", fixture.Policy);
        Assert.IsType<Rversion>(await slash.DispatchAsync("s", NinePMessage.NewMsgTversion(new Tversion(1, 4096, "9P2000")), NinePDialect.NineP2000));
        Assert.IsType<Rattach>(await slash.DispatchAsync("s", NinePMessage.NewMsgTattach(new Tattach(2, 1, NinePConstants.NoFid, "worker", "root")), NinePDialect.NineP2000));
        Assert.IsType<Rwalk>(await slash.DispatchAsync("s", NinePMessage.NewMsgTwalk(new Twalk(3, 1, 2, ["tmp", ".."])), NinePDialect.NineP2000));
        Assert.IsType<Ropen>(await slash.DispatchAsync("s", NinePMessage.NewMsgTopen(new Topen(4, 2, NinePConstants.OREAD)), NinePDialect.NineP2000));
        Assert.IsType<Rwalk>(await slash.DispatchAsync("s", NinePMessage.NewMsgTwalk(new Twalk(5, 1, 3, ["tmp", "kroot", "file"])), NinePDialect.NineP2000));
        Assert.IsType<Ropen>(await slash.DispatchAsync("s", NinePMessage.NewMsgTopen(new Topen(6, 3, NinePConstants.OREAD)), NinePDialect.NineP2000));
        Assert.Equal(["/", "/tmp/kroot/file"], slash.Opened);
        await slash.CloseSessionAsync("s");

        var trimmed = new FogKernelDispatcher(fixture.Process, "/tmp/kroot/", fixture.Policy);
        Assert.IsType<Rversion>(await trimmed.DispatchAsync("s", NinePMessage.NewMsgTversion(new Tversion(1, 4096, "9P2000")), NinePDialect.NineP2000));
        Assert.IsType<Rattach>(await trimmed.DispatchAsync("s", NinePMessage.NewMsgTattach(new Tattach(2, 1, NinePConstants.NoFid, "worker", "root")), NinePDialect.NineP2000));
        Assert.IsType<Ropen>(await trimmed.DispatchAsync("s", NinePMessage.NewMsgTopen(new Topen(3, 1, NinePConstants.OREAD)), NinePDialect.NineP2000));
        Assert.Equal(["/"], trimmed.Opened);
        await trimmed.CloseSessionAsync("s");
    }

    private static (string? Error, ushort Tag) Value(object reply)
    {
        Rerror error = Assert.IsType<Rerror>(reply);
        return (error.Ename, error.Tag);
    }

    private sealed class Policy : IFogAttachPolicy
    {
        public FogPrincipal Principal { get; } = new("worker", "boot", 1, "spki");

        public Exception? CheckFailure { get; set; }

        public int Checks { get; private set; }

        public string? LastUname { get; private set; }

        public string? LastAname { get; private set; }

        public FogPrincipal Attach(string uname, string aname, X509Certificate2? certificate)
        {
            (LastUname, LastAname) = (uname, aname);
            return Principal;
        }

        public void Check(FogPrincipal principal, X509Certificate2? certificate)
        {
            Checks++;
            if (CheckFailure is not null)
            {
                throw CheckFailure;
            }
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(KernelProcess process, Policy policy, FogKernelDispatcher dispatcher)
        {
            Process = process;
            Policy = policy;
            Dispatcher = dispatcher;
        }

        public KernelProcess Process { get; }

        public Policy Policy { get; }

        public FogKernelDispatcher Dispatcher { get; }

        public static async Task<Fixture> StartAsync(uint maxMessageSize = 65560)
        {
            KernelProcess process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
            await process.CloseAsync(await process.CreateAsync("/tmp/kroot", NinePConstants.OREAD, DMDIR | 0b111_111_111));
            await process.CloseAsync(await process.CreateAsync("/tmp/kroot/sub", NinePConstants.OREAD, DMDIR | 0b111_111_111));
            await process.CloseAsync(await process.CreateAsync("/tmp/kroot/file", NinePConstants.OWRITE, 0b110_110_110));
            int fd = await process.OpenAsync("/tmp/kroot/file", NinePConstants.OWRITE);
            await process.WriteAsync(fd, "hello world"u8.ToArray());
            await process.CloseAsync(fd);
            await process.CloseAsync(await process.CreateAsync("/tmp/kroot/big", NinePConstants.OWRITE, 0b110_110_110));
            int big = await process.OpenAsync("/tmp/kroot/big", NinePConstants.OWRITE);
            await process.WriteAsync(big, new byte[300]);
            await process.CloseAsync(big);
            var policy = new Policy();
            return new Fixture(process, policy, new FogKernelDispatcher(process, "/tmp/kroot", policy, maxMessageSize));
        }

        public Task<object> Send(NinePMessage message, string session)
            => Dispatcher.DispatchAsync(session, message, NinePDialect.NineP2000).WaitAsync(Bounded.Wait);

        public async Task InitializeAsync(string session)
        {
            _ = await Send(NinePMessage.NewMsgTversion(new Tversion(65535, 4096, "9P2000")), session);
            _ = await Send(NinePMessage.NewMsgTattach(new Tattach(1, 1, NinePConstants.NoFid, "worker", "root")), session);
        }

        public async Task CloseSessionAsync(string session) => await Dispatcher.CloseSessionAsync(session).WaitAsync(Bounded.Wait);

        public async Task<int> OpenDescriptorsAsync()
        {
            int listing = await Process.OpenAsync("/fd", NinePConstants.OREAD);
            try
            {
                return (await Process.DirReadAsync(listing)).Count(entry => !entry.Name.EndsWith("ctl", StringComparison.Ordinal));
            }
            finally
            {
                await Process.CloseAsync(listing);
            }
        }

        public Stat Stat(string path) => Process.StatAsync(path).AsTask().GetAwaiter().GetResult();

        public async Task<byte[]> BytesAsync(string path)
        {
            int fd = await Process.OpenAsync(path, NinePConstants.OREAD);
            try
            {
                return (await Process.ReadAsync(fd, 4096)).ToArray();
            }
            finally
            {
                await Process.CloseAsync(fd);
            }
        }

        public async Task CreateAsync(string path, byte[] data)
        {
            await Process.CloseAsync(await Process.CreateAsync(path, NinePConstants.OWRITE, 0b110_110_110));
            int fd = await Process.OpenAsync(path, NinePConstants.OWRITE);
            if (data.Length > 0)
            {
                await Process.WriteAsync(fd, data);
            }

            await Process.CloseAsync(fd);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
