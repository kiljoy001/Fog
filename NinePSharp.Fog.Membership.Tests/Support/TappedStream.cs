using System.Buffers.Binary;

namespace NinePSharp.Fog.Membership.Tests.Support;

/// <summary>
/// A connection to the data node that tells whether its client hung up, and that can make the
/// server's every Rwrite say one byte fewer was written than was sent.
/// </summary>
internal sealed class TappedStream(Stream inner, bool shortWrites = false) : Stream
{
    private const byte Rwrite = 119;
    private byte[] pending = [];
    private int offset;

    public bool Disposed { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush() => inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!shortWrites)
        {
            return await inner.ReadAsync(buffer, cancellationToken);
        }

        if (offset == pending.Length)
        {
            byte[] size = new byte[4];
            await inner.ReadExactlyAsync(size, cancellationToken);
            pending = new byte[BinaryPrimitives.ReadUInt32LittleEndian(size)];
            size.CopyTo(pending, 0);
            await inner.ReadExactlyAsync(pending.AsMemory(4), cancellationToken);
            offset = 0;
            if (pending[4] == Rwrite)
            {
                Span<byte> count = pending.AsSpan(7, 4);
                BinaryPrimitives.WriteUInt32LittleEndian(count, BinaryPrimitives.ReadUInt32LittleEndian(count) - 1);
            }
        }

        int taken = Math.Min(buffer.Length, pending.Length - offset);
        pending.AsMemory(offset, taken).CopyTo(buffer);
        offset += taken;
        return taken;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        inner.WriteAsync(buffer, cancellationToken);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        inner.WriteAsync(buffer, offset, count, cancellationToken);

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask DisposeAsync()
    {
        Disposed = true;
        await inner.DisposeAsync();
        await base.DisposeAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Disposed = true;
            inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
