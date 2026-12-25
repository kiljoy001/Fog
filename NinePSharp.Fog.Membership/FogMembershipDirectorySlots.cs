using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NinePSharp.Client;
using NinePSharp.Constants;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Membership;

/// <summary>A membership table's slots in a directory of this host, written through to the disk.</summary>
public sealed class FogMembershipDirectorySlots : IFogMembershipLockedSlots
{
    private readonly string directory;

    public FogMembershipDirectorySlots(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        this.directory = directory;
    }

    public Task<IAsyncDisposable?> TryLockAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.OpenOrCreate,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
            };
            return Task.FromResult<IAsyncDisposable?>(new FileStream(Path.Combine(directory, FogMembershipStore.LockName), options));
        }
        catch (IOException)
        {
            return Task.FromResult<IAsyncDisposable?>(null);
        }
    }

    public async Task<byte[]?> ReadAsync(string slot, CancellationToken cancellationToken)
    {
        string path = Path.Combine(directory, slot);
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false) : null;
    }

    public async Task WriteAsync(string slot, byte[] bytes, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var options = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write,
            Share = FileShare.None,
            Options = FileOptions.WriteThrough,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        };
        await using var stream = new FileStream(Path.Combine(directory, slot), options);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        // Stryker disable once Boolean,Statement : what reaches the disk past the page cache shows only across a power loss
        stream.Flush(flushToDisk: true);
    }
}
