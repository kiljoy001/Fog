using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NinePSharp.Client;
using NinePSharp.Constants;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// A membership table's slots in a directory of a 9P file server: the cluster's data node, whose
/// gefs holds the cluster's data. Each read, write or lock is a session of its own on a connection
/// the caller makes (and authenticates), attached as the user to the tree named. The data node is
/// set up by hand, as the cluster's data node is: its operator makes the directory, the slot files
/// <c>member.0</c> and <c>member.1</c>, and the lock file <c>member.lock</c> exclusive
/// (<c>chmod +l</c>), each readable and writable by the silos' user alone. A silo creates nothing
/// there: a slot or lock that is not there is an error, and an empty slot holds no table yet.
/// The lock is held while a session keeps the lock file open, so a silo that dies or loses its
/// connection lets it go as gefs clunks its fids.
/// </summary>
public sealed class FogMembershipNinePSlots : IFogMembershipLockedSlots
{
    private const uint Root = 1;
    private const uint File = 2;
    private readonly Func<CancellationToken, Task<Stream>> connect;
    private readonly string user;
    private readonly string tree;
    private readonly string[] directory;
    private readonly uint messageSize;

    public FogMembershipNinePSlots(Func<CancellationToken, Task<Stream>> connect, string user, string tree, IReadOnlyList<string> directory, uint messageSize = 8192 + 24)
    {
        ArgumentNullException.ThrowIfNull(connect);
        ArgumentException.ThrowIfNullOrEmpty(user);
        ArgumentNullException.ThrowIfNull(tree);

        // Stryker disable once Statement : Any refuses a null directory with the same ArgumentNullException
        ArgumentNullException.ThrowIfNull(directory);
        if (directory.Any(name => string.IsNullOrEmpty(name) || name is "." or ".." || name.Contains('/')))
        {
            throw new ArgumentException("Invalid directory name.", nameof(directory));
        }

        this.connect = connect;
        this.user = user;
        this.tree = tree;
        this.directory = [.. directory];
        this.messageSize = messageSize;
    }

    public async Task<byte[]?> ReadAsync(string slot, CancellationToken cancellationToken)
    {
        await using NinePSequentialClient client = await AttachAsync(cancellationToken).ConfigureAwait(false);
        int walked = await WalkAsync(client, [.. directory, slot], cancellationToken).ConfigureAwait(false);
        if (walked != directory.Length + 1)
        {
            return null;
        }

        await client.ExchangeAsync<Ropen>(tag => new Topen(tag, File, NinePConstants.OREAD), cancellationToken).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        uint count = client.MessageSize - 24;
        while (true)
        {
            var read = await client.ExchangeAsync<Rread>(tag => new Tread(tag, File, (ulong)bytes.Length, count), cancellationToken).ConfigureAwait(false);
            if (read.Data.Length == 0)
            {
                break;
            }

            bytes.Write(read.Data.Span);
        }

        await client.ExchangeAsync<Rclunk>(tag => new Tclunk(tag, File), cancellationToken).ConfigureAwait(false);
        return bytes.ToArray();
    }

    public async Task WriteAsync(string slot, byte[] bytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        await using NinePSequentialClient client = await AttachAsync(cancellationToken).ConfigureAwait(false);
        int walked = await WalkAsync(client, [.. directory, slot], cancellationToken).ConfigureAwait(false);
        if (walked != directory.Length + 1)
        {
            throw new IOException("The membership table's slot " + slot + " is not on the data node.");
        }

        await client.ExchangeAsync<Ropen>(tag => new Topen(tag, File, (byte)(NinePConstants.OWRITE | NinePConstants.OTRUNC)), cancellationToken).ConfigureAwait(false);
        int offset = 0;
        while (offset < bytes.Length)
        {
            byte[] fragment = bytes.AsSpan(offset, Math.Min(bytes.Length - offset, (int)client.MessageSize - 24)).ToArray();
            var write = await client.ExchangeAsync<Rwrite>(tag => new Twrite(tag, File, (ulong)offset, fragment), cancellationToken).ConfigureAwait(false);
            if (write.Count != fragment.Length)
            {
                throw new IOException("Short write to the membership table.");
            }

            offset += fragment.Length;
        }

        await client.ExchangeAsync<Rclunk>(tag => new Tclunk(tag, File), cancellationToken).ConfigureAwait(false);
    }

    public async Task<IAsyncDisposable?> TryLockAsync(CancellationToken cancellationToken)
    {
        NinePSequentialClient client = await AttachAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            int walked = await WalkAsync(client, [.. directory, FogMembershipStore.LockName], cancellationToken).ConfigureAwait(false);
            if (walked != directory.Length + 1)
            {
                throw new IOException("The membership table's lock is not on the data node.");
            }

            await client.ExchangeAsync<Ropen>(tag => new Topen(tag, File, NinePConstants.OREAD), cancellationToken).ConfigureAwait(false);

            // The lock is held while this session keeps the file open; a hang up lets it go.
            return new Held(client);
        }
        catch (NinePException error) when (Busy(error.Message))
        {
            await client.DisposeAsync().ConfigureAwait(false);
            return null;
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // gefs refuses a second open of an exclusive file while the first is open.
    internal static bool Busy(string message) =>
        message.Contains("locked", StringComparison.Ordinal) ||
        message.Contains("in use", StringComparison.Ordinal);

    // How many names of the path the walk took. A walk whose first name fails is an error in 9P,
    // not a short walk; either way the new fid is left unset unless every name was taken.
    private static async Task<int> WalkAsync(NinePSequentialClient client, string[] path, CancellationToken cancellationToken)
    {
        // Stryker disable once Block : an emptied catch returns the same 0 the walk took
        try
        {
            var walk = await client.ExchangeAsync<Rwalk>(tag => new Twalk(tag, Root, File, path), cancellationToken).ConfigureAwait(false);
            return walk.Wqid.Length;
        }
        catch (NinePException)
        {
            return 0;
        }
    }

    private async Task<NinePSequentialClient> AttachAsync(CancellationToken cancellationToken)
    {
        var client = new NinePSequentialClient(await connect(cancellationToken).ConfigureAwait(false), messageSize);
        try
        {
            await client.NegotiateAsync(cancellationToken).ConfigureAwait(false);
            await client.ExchangeAsync<Rattach>(tag => new Tattach(tag, Root, NinePConstants.NoFid, user, tree), cancellationToken).ConfigureAwait(false);
            return client;
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Hanging up lets the lock go: the data node clunks every fid of a session that ends.
    private sealed class Held : IAsyncDisposable
    {
        private readonly NinePSequentialClient client;

        internal Held(NinePSequentialClient client) => this.client = client;

        public ValueTask DisposeAsync() => client.DisposeAsync();
    }
}
