using Microsoft.Win32.SafeHandles;

namespace NinePSharp.Fog.Gefs;

// A device kept in an ordinary file on a local disk, made at its full size and held exclusively,
// as gefs -f uses a file. The size is not preallocated: where the host's file system keeps sparse
// files, the file takes only the blocks gefs has written, and a write the host has no room for
// fails as a device's would. On Unix the file is made its owner's alone, readable and writable by
// no one else from the moment it exists: what the store holds is no one else's to read.
internal sealed class FileDevice : Device, IDisposable
{
    private readonly FileStream file;

    private FileDevice(FileStream file) => this.file = file;

    public override long Size => RandomAccess.GetLength(Handle);

    private SafeFileHandle Handle => file.SafeFileHandle;

    public static FileDevice Create(string path, long blocks)
    {
        long size = blocks * Format.BlockSize;
        var file = new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            BufferSize = 0,

            // Stryker disable once Conditional : the gate runs on Linux, where this is never Windows
            UnixCreateMode = OperatingSystem.IsWindows() ? null : UnixFileMode.UserRead | UnixFileMode.UserWrite,
        });
        RandomAccess.SetLength(file.SafeFileHandle, size);
        return new FileDevice(file);
    }

    public static FileDevice Open(string path)
    {
        if (new FileInfo(path).Length % Format.BlockSize != 0)
        {
            throw new GefsException("device size is not a whole number of blocks");
        }

        return new FileDevice(new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, bufferSize: 0));
    }

    public override void Read(long offset, Span<byte> block)
    {
        while (!block.IsEmpty)
        {
            int n = RandomAccess.Read(Handle, block, offset);
            if (n == 0)
            {
                throw new GefsException("i/o error");
            }

            block = block[n..];
            offset += n;
        }
    }

    public override void Write(long offset, ReadOnlySpan<byte> block) => RandomAccess.Write(Handle, block, offset);

    public override void Flush() => RandomAccess.FlushToDisk(Handle);

    public void Dispose() => file.Dispose();
}
