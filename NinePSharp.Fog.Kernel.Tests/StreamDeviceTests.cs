using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel.Tests.Support;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

public sealed class StreamDeviceTests
{
    private static readonly ResourceOperationContext Context = new(new ResourceOperationId("stream", 1), 1, "glenda");

    [Fact]
    public async Task StreamDeviceInstallsReadsWritesStatsAndClunks()
    {
        var device = new StreamDevice();
        var stream = new TrackingStream("abcd");
        ResourceOpenHandle handle = device.Install(stream);

        Assert.Equal(StreamDevice.Provider, handle.Resource.Identity.Provider);
        Assert.Equal("ab", Encoding.ASCII.GetString((await device.ReadAsync(handle, 0, 2, default)).Span));
        uint written = await device.WriteAsync(handle, 0, "XY"u8.ToArray(), Context, default);

        Assert.Equal(2u, written);
        Assert.Equal(1, stream.Flushes);
        Assert.Equal("abXY", stream.Text);
        ResourceStat stat = await device.StatAsync(handle.Resource, default);
        Assert.Equal(handle.Resource.Identity.Device, stat.Name);
        Assert.Equal(0b110_110_110u, stat.Mode);
        Assert.Equal(("none", "none", "none"), (stat.User, stat.Group, stat.LastModifier));

        await device.ClunkAsync(handle, Context, default);

        Assert.True(stream.Disposed);
        await device.ClunkAsync(handle, Context, default);
    }

    [Fact]
    public async Task StreamPeerExposesItsHandleAndTransfersBytes()
    {
        var stream = new TrackingStream("abcd");
        var peer = new StreamPeer(stream);

        Assert.Equal("stream", peer.Handle.Resource.Identity.Provider);
        Assert.Equal("stream", peer.Handle.HandleId);
        Assert.Equal(QidType.QTFILE, peer.Handle.Resource.Qid.Type);
        Assert.Equal("ab", Encoding.ASCII.GetString((await peer.ReadAsync(peer.Handle, 0, 2, default)).Span));
        uint written = await peer.WriteAsync(peer.Handle, 0, "XY"u8.ToArray(), Context, default);

        Assert.Equal(2u, written);
        Assert.Equal(1, stream.Flushes);
        Assert.Equal("abXY", stream.Text);
        await peer.ClunkAsync(peer.Handle, Context, default);
        await Assert.ThrowsAsync<NotSupportedException>(() => peer.StatAsync(peer.Handle.Resource, default).AsTask());
    }

    [Fact]
    public async Task StreamLeaseKillsItsHolderAndDisposesTheStream()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        Process holder = init.ForkProcess(RforkFlags.Proc, async process => await process.SleepAsync(60000));
        var stream = new TrackingStream();
        var lease = new StreamLease(stream, holder);

        await lease.DisposeAsync();

        Assert.True(stream.Disposed);
        Waitmsg wait = await init.WaitAsync().WaitAsync(KernelDriver.Bound);
        Assert.Contains("kill", wait.Message, StringComparison.Ordinal);
    }

    private sealed class TrackingStream : Stream
    {
        private readonly MemoryStream inner;

        public TrackingStream(string? text = null)
            => inner = new MemoryStream(Encoding.ASCII.GetBytes(text ?? string.Empty));

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => true;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public int Flushes { get; private set; }

        public bool Disposed { get; private set; }

        public string Text => Encoding.ASCII.GetString(inner.ToArray());

        public override void Flush()
        {
            inner.Flush();
            Flushes++;
        }

        public override int Read(byte[] buffer, int offset, int count)
            => inner.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin)
            => inner.Seek(offset, origin);

        public override void SetLength(long value)
            => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count)
            => inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                Disposed = true;
            }

            base.Dispose(disposing);
        }
    }
}
