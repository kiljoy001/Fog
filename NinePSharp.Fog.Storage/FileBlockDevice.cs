using Microsoft.Win32.SafeHandles;

namespace NinePSharp.Fog.Storage;

// A host's ordinary file as a block store: the same interface a browser backend supplies over
// OPFS or IndexedDB, with no path or OS file type in the interface above this class.
public sealed class FileBlockDevice : IBlockDevice
{
    private readonly SafeFileHandle handle;

    private FileBlockDevice(SafeFileHandle handle, int blockSize, long blocks)
    {
        this.handle = handle;
        BlockSize = blockSize;
        Blocks = blocks;
    }

    public int BlockSize { get; }

    public long Blocks { get; }

    public static FileBlockDevice Create(string path, long blocks, int blockSize)
    {
        SafeFileHandle handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, FileOptions.Asynchronous, blocks * blockSize);
        RandomAccess.SetLength(handle, blocks * blockSize);
        return new FileBlockDevice(handle, blockSize, blocks);
    }

    public static FileBlockDevice Open(string path, int blockSize)
    {
        long length = new FileInfo(path).Length;
        if (length % blockSize != 0)
        {
            throw new IOException("device size is not a whole number of blocks");
        }

        return new FileBlockDevice(File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, FileOptions.Asynchronous), blockSize, length / blockSize);
    }

    public async ValueTask ReadAsync(long block, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        long offset = block * BlockSize;
        while (!buffer.IsEmpty)
        {
            int read = await RandomAccess.ReadAsync(handle, buffer, offset, cancellationToken);
            if (read == 0)
            {
                throw new IOException("i/o error");
            }

            buffer = buffer[read..];
            offset += read;
        }
    }

    public async ValueTask WriteAsync(long block, ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
    {
        long offset = block * BlockSize;
        while (!buffer.IsEmpty)
        {
            await RandomAccess.WriteAsync(handle, buffer, offset, cancellationToken);
            int written = buffer.Length;
            offset += written;
            buffer = ReadOnlyMemory<byte>.Empty;
        }
    }

    public ValueTask SyncAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RandomAccess.FlushToDisk(handle);
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        handle.Dispose();
        return ValueTask.CompletedTask;
    }
}
