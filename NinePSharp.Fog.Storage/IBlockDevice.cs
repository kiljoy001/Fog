namespace NinePSharp.Fog.Storage;

// The universal durable block store under gefs. A host supplies fixed-size blocks by number; it
// need not expose files, paths or an operating-system API. The block size is the store's, and a
// sync makes every block written before it durable.
public interface IBlockDevice : IAsyncDisposable
{
    int BlockSize { get; }

    long Blocks { get; }

    ValueTask ReadAsync(long block, Memory<byte> buffer, CancellationToken cancellationToken);

    ValueTask WriteAsync(long block, ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken);

    // Returns once every write before this call has reached stable storage.
    ValueTask SyncAsync(CancellationToken cancellationToken);
}
