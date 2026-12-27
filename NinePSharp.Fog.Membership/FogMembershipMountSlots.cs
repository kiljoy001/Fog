using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// The table's slots and lock as files in a Fog process's namespace, in a directory of the data
/// node's gefs that the process has mounted, as 9fs mounts a file server under <c>/n</c>. The
/// kernel turns each call into 9P on the one mount. What is missing is made the first time it is
/// needed: the directory, a slot by its first save, and the lock as an exclusive file, created
/// open and so already held. A lock is held while its file is open and let go by its close, or
/// by the mount's end, when the data node clunks every fid of the session.
/// </summary>
public sealed class FogMembershipMountSlots : IFogMembershipLockedSlots
{
    private const uint DirectoryBit = 0x80000000;
    private const uint ExclusiveBit = 0x20000000;
    private const int Chunk = 8192;

    // The kernel's own error, as errstr(2) gives it ahead of the name it concerns.
    private const string NotExist = "file does not exist";

    // The kernel's process takes one system call at a time from this table.
    private readonly SemaphoreSlim gate;
    private readonly Process process;
    private readonly string directory;

    public FogMembershipMountSlots(Process process, string directory)
        : this(process, directory, new SemaphoreSlim(1, 1))
    {
    }

    private FogMembershipMountSlots(Process process, string directory, SemaphoreSlim gate)
    {
        ArgumentNullException.ThrowIfNull(process);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        if (!directory.StartsWith('/') || directory.Split('/').Skip(1).Any(name => name is "" or "." or ".."))
        {
            throw new ArgumentException("The table's directory is a rooted path of plain names.", nameof(directory));
        }

        this.process = process;
        this.directory = directory;
        this.gate = gate;
    }

    /// <summary>Slots and a lock of their own in a directory below this one, over the same process.</summary>
    public FogMembershipMountSlots Under(string name) => new(process, Path(name), gate);

    public async Task<byte[]?> ReadAsync(string slot, CancellationToken cancellationToken)
    {
        string path = Path(slot);
        using Held held = await HoldAsync(cancellationToken).ConfigureAwait(false);
        int fd;
        try
        {
            fd = await process.OpenAsync(path, NinePConstants.OREAD).ConfigureAwait(false);
        }
        catch (SyscallException error) when (Missing(error))
        {
            return null;
        }

        try
        {
            using var bytes = new MemoryStream();
            while (true)
            {
                ReadOnlyMemory<byte> read = await process.PReadAsync(fd, Chunk, bytes.Length, cancellationToken).ConfigureAwait(false);
                if (read.Length == 0)
                {
                    return bytes.ToArray();
                }

                bytes.Write(read.Span);
            }
        }
        finally
        {
            await process.CloseAsync(fd).ConfigureAwait(false);
        }
    }

    public async Task WriteAsync(string slot, byte[] bytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        string path = Path(slot);
        using Held held = await HoldAsync(cancellationToken).ConfigureAwait(false);
        int fd = await CreateAsync(path, NinePConstants.OWRITE, 0x180).ConfigureAwait(false);
        try
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                ReadOnlyMemory<byte> fragment = bytes.AsMemory(offset, Math.Min(Chunk, bytes.Length - offset));
                int written = await process.PWriteAsync(fd, fragment, offset, cancellationToken).ConfigureAwait(false);
                if (written != fragment.Length)
                {
                    throw new IOException("Short write to the membership table.");
                }

                offset += written;
            }
        }
        finally
        {
            await process.CloseAsync(fd).ConfigureAwait(false);
        }
    }

    public async Task<IAsyncDisposable?> TryLockAsync(CancellationToken cancellationToken)
    {
        string path = Path(FogMembershipStore.LockName);
        using Held held = await HoldAsync(cancellationToken).ConfigureAwait(false);
        Lock? taken = null;
        try
        {
            taken = new Lock(this, await CreateAsync(path, NinePConstants.OREAD, ExclusiveBit | 0x180).ConfigureAwait(false));
        }
        catch (SyscallException error) when (Busy(error.Message))
        {
        }

        return taken;
    }

    // gefs refuses a second open of an exclusive file while the first is open.
    internal static bool Busy(string message) =>
        message.StartsWith("open/create -- file is locked", StringComparison.Ordinal) ||
        message.StartsWith("resource in use", StringComparison.Ordinal);

    private static bool Missing(SyscallException error) => error.Message.StartsWith(NotExist, StringComparison.Ordinal);

    private string Path(string slot)
    {
        ArgumentException.ThrowIfNullOrEmpty(slot);
        if (slot is "." or ".." || slot.Contains('/'))
        {
            throw new ArgumentException("A slot is a plain name in the table's directory.", nameof(slot));
        }

        return directory + "/" + slot;
    }

    // create(2): makes the file, or opens and truncates the one that is there, whichever silo
    // made it. The directories above it that the mount lacks are made first.
    private async Task<int> CreateAsync(string path, int mode, uint permissions)
    {
        try
        {
            return await process.CreateAsync(path, mode, permissions).ConfigureAwait(false);
        }
        catch (SyscallException error) when (Missing(error))
        {
        }

        await MakeDirectoryAsync().ConfigureAwait(false);
        return await process.CreateAsync(path, mode, permissions).ConfigureAwait(false);
    }

    private async Task MakeDirectoryAsync()
    {
        string path = string.Empty;
        foreach (string name in directory.Split('/').Skip(1))
        {
            path += "/" + name;
            if (!await ThereAsync(path).ConfigureAwait(false))
            {
                await MakeAsync(path).ConfigureAwait(false);
            }
        }
    }

    private async Task MakeAsync(string path)
    {
        try
        {
            await process.CloseAsync(await process.CreateAsync(path, NinePConstants.OREAD, DirectoryBit | 0x1C0).ConfigureAwait(false)).ConfigureAwait(false);
        }
        catch (SyscallException)
        {
            // Another silo may have made it since; the error is told only if none has.
            if (!await ThereAsync(path).ConfigureAwait(false))
            {
                throw;
            }
        }
    }

    private async Task<bool> ThereAsync(string path)
    {
        bool there = false;
        try
        {
            await process.StatAsync(path).ConfigureAwait(false);
            there = true;
        }
        catch (SyscallException error) when (Missing(error))
        {
        }

        return there;
    }

    private async Task<Held> HoldAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Held(gate);
    }

    private sealed class Held(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Release();
    }

    private sealed class Lock(FogMembershipMountSlots slots, int fd) : IAsyncDisposable
    {
        private int closed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0)
            {
                return;
            }

            using Held held = await slots.HoldAsync(CancellationToken.None).ConfigureAwait(false);
            await slots.process.CloseAsync(fd).ConfigureAwait(false);
        }
    }
}
