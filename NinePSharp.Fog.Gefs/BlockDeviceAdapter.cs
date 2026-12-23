using NinePSharp.Fog.Storage;

namespace NinePSharp.Fog.Gefs;

// gefs still runs synchronously, block by block. This adapter is the one seam: the store sees a
// Device, and the host supplies any IBlockDevice, file or browser, beneath it.
internal sealed class BlockDeviceAdapter : Device, IDisposable
{
    private readonly IBlockDevice blocks;

    public BlockDeviceAdapter(IBlockDevice blocks) => this.blocks = blocks;

    public override long Size => blocks.Blocks * blocks.BlockSize;

    public override TimeSpan Patience => TimeSpan.FromMinutes(1);

    public override void Read(long offset, Span<byte> block)
    {
        byte[] buffer = new byte[blocks.BlockSize];
        blocks.ReadAsync(offset / blocks.BlockSize, buffer, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        buffer.AsSpan(0, block.Length).CopyTo(block);
    }

    public override void Write(long offset, ReadOnlySpan<byte> block)
    {
        byte[] buffer = block.ToArray();
        blocks.WriteAsync(offset / blocks.BlockSize, buffer, CancellationToken.None).AsTask().GetAwaiter().GetResult();
    }

    public override void Flush() => blocks.SyncAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public void Dispose() => blocks.DisposeAsync().AsTask().GetAwaiter().GetResult();
}
