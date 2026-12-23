using NinePSharp.Constants;
using NinePSharp.Fog.Server;
using NinePSharp.Interfaces;
using NinePSharp.Messages;
using Xunit;

namespace NinePSharp.Fog.Server.Tests;

public sealed class DriveFidTrackerTests
{
    [Fact]
    public void ShortHeaderIsRejectedButSevenByteAttachThrows()
    {
        var tracker = new DriveFidTracker();
        Assert.False(tracker.Track(new byte[6]));
        var attach = new byte[7];
        attach[4] = (byte)MessageTypes.Tattach;
        Assert.Throws<ArgumentOutOfRangeException>(() => tracker.Track(attach));
    }

    [Fact]
    public void PrefixLookalikeIsNotTheDrive()
    {
        var tracker = new DriveFidTracker();
        tracker.Track(Frame(new Tattach(1, 0, NinePConstants.NoFid, "glenda", string.Empty)));
        tracker.Track(Frame(new Twalk(2, 0, 1, ["ram", "n", "locality"])));
        Assert.False(tracker.Track(Frame(new Tclunk(3, 1))));
    }

    [Fact]
    public void PersistOnlyWhenTheFidIsUnderLocal()
    {
        var tracker = new DriveFidTracker();
        Assert.False(tracker.Track(Frame(new Tattach(1, 0, NinePConstants.NoFid, "glenda", string.Empty))));
        Assert.False(tracker.Track(Frame(new Twalk(2, 0, 1, ["ram"]))));
        Assert.False(tracker.Track(Frame(new Twalk(3, 1, 2, ["n"]))));
        Assert.False(tracker.Track(Frame(new Twalk(4, 2, 3, ["local"]))));
        Assert.True(tracker.Track(Frame(new Tcreate(5, 3, "file", 0b110_100_100, NinePConstants.OWRITE))));
        Assert.Equal("ram/n/local/file", tracker.PathOf(3));

        Assert.False(tracker.Track(Frame(new Topen(6, 3, NinePConstants.OREAD))));
        for (int index = 0; index < 8; index++)
        {
            Assert.False(tracker.Track(Frame(new Twrite((ushort)(10 + index), 3, (ulong)index, "x"u8.ToArray()))));
        }

        Assert.True(tracker.Track(Frame(new Tclunk(20, 3))));
        Assert.False(tracker.Knows(3));
    }

    [Fact]
    public void AFidOutsideTheDriveNeverPersists()
    {
        var tracker = new DriveFidTracker();
        tracker.Track(Frame(new Tattach(1, 0, NinePConstants.NoFid, "glenda", string.Empty)));
        tracker.Track(Frame(new Twalk(2, 0, 1, ["host"])));
        Assert.False(tracker.Track(Frame(new Tcreate(3, 1, "file", 0b110_100_100, NinePConstants.OWRITE))));
        Assert.False(tracker.Track(Frame(new Tclunk(4, 1))));
    }

    [Fact]
    public void ShortRequestsAndUnknownFidsUseTheRoot()
    {
        var tracker = new DriveFidTracker();
        Assert.False(tracker.Track(new byte[6]));
        Assert.False(tracker.Track(new byte[7]));
        Assert.Equal(string.Empty, tracker.PathOf(99));
        tracker.Track(Frame(new Twalk(2, 99, 100, ["x"])));
        Assert.Equal("x", tracker.PathOf(100));
        tracker.Track(Frame(new Tcreate(3, 99, "file", 0b110_100_100, NinePConstants.OWRITE)));
        Assert.Equal("file", tracker.PathOf(99));
        Assert.False(tracker.Track(Frame(new Tclunk(4, 200))));
    }

    [Fact]
    public void VersionClearsAKnownHostFid()
    {
        var tracker = new DriveFidTracker();
        tracker.Track(Frame(new Tattach(1, 0, NinePConstants.NoFid, "glenda", string.Empty)));
        tracker.Track(Frame(new Twalk(2, 0, 1, ["host"])));
        Assert.True(tracker.Knows(1));
        tracker.Track(Frame(new Tversion(NinePConstants.NoTag, 8192, "9P2000")));
        Assert.False(tracker.Knows(1));
    }

    [Fact]
    public void WalkHandlesMultipleNamesDotAndDotDot()
    {
        var tracker = new DriveFidTracker();
        tracker.Track(Frame(new Tattach(1, 0, NinePConstants.NoFid, "glenda", string.Empty)));
        tracker.Track(Frame(new Twalk(2, 0, 1, ["ram", "n"])));
        Assert.Equal("ram/n", tracker.PathOf(1));
        tracker.Track(Frame(new Twalk(3, 1, 2, [".."])));
        Assert.Equal("ram", tracker.PathOf(2));
        tracker.Track(Frame(new Twalk(4, 2, 3, ["."])));
        Assert.Equal("ram", tracker.PathOf(3));
        tracker.Track(Frame(new Twalk(5, 3, 4, [string.Empty])));
        Assert.Equal("ram", tracker.PathOf(4));
        tracker.Track(Frame(new Twalk(6, 0, 5, [".."])));
        Assert.Equal(string.Empty, tracker.PathOf(5));
    }

    [Fact]
    public void CreatingLocalFromItsParentPersistsAndAChildClunkPersists()
    {
        var tracker = new DriveFidTracker();
        tracker.Track(Frame(new Tattach(1, 0, NinePConstants.NoFid, "glenda", string.Empty)));
        tracker.Track(Frame(new Twalk(2, 0, 1, ["ram", "n"])));
        Assert.True(tracker.Track(Frame(new Tcreate(3, 1, "local", 0b110_100_100, NinePConstants.OWRITE))));
        tracker.Track(Frame(new Twalk(4, 0, 2, ["ram", "n", "local"])));
        tracker.Track(Frame(new Tcreate(5, 2, "file", 0b110_100_100, NinePConstants.OWRITE)));
        Assert.True(tracker.Track(Frame(new Tclunk(6, 2))));
    }

    [Fact]
    public void RemovePersistsAndVersionResets()
    {
        var tracker = new DriveFidTracker();
        RootLocal(tracker, 1, 2);
        Assert.True(tracker.Track(Frame(new Tcreate(4, 2, "file", 0b110_100_100, NinePConstants.OWRITE))));
        Assert.True(tracker.Track(Frame(new Tremove(5, 2))));
        Assert.False(tracker.Track(Frame(new Tversion(NinePConstants.NoTag, 8192, "9P2000"))));
        Assert.False(tracker.Knows(2));
    }

    private static void RootLocal(DriveFidTracker tracker, uint root, uint local)
    {
        tracker.Track(Frame(new Tattach(1, root, NinePConstants.NoFid, "glenda", string.Empty)));
        tracker.Track(Frame(new Twalk(2, root, 10, ["ram"])));
        tracker.Track(Frame(new Twalk(3, 10, 11, ["n"])));
        tracker.Track(Frame(new Twalk(4, 11, local, ["local"])));
    }

    private static byte[] Frame(ISerializable message)
    {
        var frame = new byte[message.Size];
        message.WriteTo(frame);
        return frame;
    }
}
