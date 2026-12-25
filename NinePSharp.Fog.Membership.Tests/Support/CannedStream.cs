using System.Buffers.Binary;
using System.Text;

namespace NinePSharp.Fog.Membership.Tests.Support;

/// <summary>
/// A data node that agrees to 9P2000 and then refuses the attach, whatever is sent to it: what is
/// written is dropped, and the replies are read in order. It tells whether its client hung up.
/// </summary>
internal sealed class CannedStream : Stream
{
    private readonly MemoryStream replies = new();

    internal CannedStream()
    {
        Reply(101, 65535, [.. Bytes4(8192), .. String("9P2000")]);
        Reply(107, 0, String("no such tree"));
        replies.Position = 0;
    }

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

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => replies.Read(buffer, offset, count);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
    }

    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }

    private static byte[] Bytes4(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] String(string text)
    {
        byte[] body = Encoding.UTF8.GetBytes(text);
        byte[] bytes = new byte[2 + body.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, (ushort)body.Length);
        body.CopyTo(bytes, 2);
        return bytes;
    }

    private void Reply(byte type, ushort tag, byte[] body)
    {
        byte[] head = new byte[7];
        BinaryPrimitives.WriteUInt32LittleEndian(head, (uint)(7 + body.Length));
        head[4] = type;
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(5), tag);
        replies.Write(head);
        replies.Write(body);
    }
}
