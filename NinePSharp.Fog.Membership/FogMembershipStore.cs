using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NinePSharp.Client;
using NinePSharp.Constants;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// The durable <c>fogmember-v1</c> table: two slot files, <c>member.0</c> and <c>member.1</c>,
/// written in turn, each holding the whole table sealed by a SHA-256 of its bytes. A save writes
/// the slot the last save did not, so a write torn by a crash leaves the other slot whole; a load
/// takes the sealed slot written last. The table's rows and votes are the same LibTab records the
/// control protocol carries.
/// </summary>
public sealed class FogMembershipStore
{
    internal const string Magic = "fogmembertable-v1";
    internal const string LockName = "member.lock";
    internal static readonly string[] SlotNames = ["member.0", "member.1"];

    private readonly IFogMembershipSlots slots;
    private readonly int maximumBytes;
    private readonly int maximumRows;
    private long writes;

    public FogMembershipStore(IFogMembershipSlots slots, int maximumBytes = FogMembershipCodec.DefaultMaximumBytes, int maximumRows = FogMembershipCodec.DefaultMaximumRows)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumBytes);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumRows);
        this.slots = slots;
        this.maximumBytes = maximumBytes;
        this.maximumRows = maximumRows;
    }

    /// <summary>The number of the last save, read or written: the slot it went to is its parity.</summary>
    public long Writes => Interlocked.Read(ref writes);

    /// <summary>The table the last whole save holds, or null when no slot holds one.</summary>
    public async Task<FogMembershipSnapshot?> LoadAsync(CancellationToken cancellationToken = default)
    {
        (FogMembershipSnapshot Snapshot, long Writes)? best = null;
        foreach (string slot in SlotNames)
        {
            byte[]? bytes = await slots.ReadAsync(slot, cancellationToken).ConfigureAwait(false);
            if (bytes is null || !TryDecode(bytes, maximumBytes, maximumRows, out FogMembershipSnapshot? snapshot, out long count))
            {
                continue;
            }

            if (best is null || count > best.Value.Writes)
            {
                best = (snapshot!, count);
            }
        }

        if (best is null)
        {
            return null;
        }

        Interlocked.Exchange(ref writes, best.Value.Writes);
        return best.Value.Snapshot;
    }

    /// <summary>Writes the whole table to the slot the last save did not use.</summary>
    public async Task SaveAsync(FogMembershipSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        long next = Interlocked.Read(ref writes) + 1;
        byte[] bytes = Encode(snapshot, next, maximumBytes, maximumRows);
        await slots.WriteAsync(SlotNames[next % 2], bytes, cancellationToken).ConfigureAwait(false);
        Interlocked.Exchange(ref writes, next);
    }

    internal static byte[] Encode(FogMembershipSnapshot snapshot, long writes, int maximumBytes, int maximumRows)
    {
        // Stryker disable once Boolean : a load reads back the meta reply's boot, version, etag and count, never its Ok
        byte[] meta = FogMembershipCodec.SerializeReply(
            new FogMembershipReply(FogMembershipOp.Init, snapshot.Boot, true, null, snapshot.Version, snapshot.TableEtag, snapshot.Rows.Count),
            maximumBytes);
        byte[] rows = FogMembershipCodec.SerializeRows(snapshot.Rows, maximumBytes, maximumRows);
        byte[] votes = FogMembershipCodec.SerializeVotes(snapshot.Votes, maximumBytes, maximumRows);
        string header = string.Join(
            ' ',
            Magic,
            snapshot.ServiceId,
            snapshot.ClusterId,
            writes.ToString(CultureInfo.InvariantCulture),
            snapshot.Sequence.ToString(CultureInfo.InvariantCulture),
            meta.Length.ToString(CultureInfo.InvariantCulture),
            rows.Length.ToString(CultureInfo.InvariantCulture),
            votes.Length.ToString(CultureInfo.InvariantCulture)) + "\n";
        using var body = new MemoryStream();
        body.Write(Encoding.ASCII.GetBytes(header));
        body.Write(meta);
        body.Write(rows);
        body.Write(votes);
        byte[] sealedPart = body.ToArray();
        body.Write(Encoding.ASCII.GetBytes("sha256 " + Convert.ToHexStringLower(SHA256.HashData(sealedPart)) + "\n"));
        return body.ToArray();
    }

    internal static bool TryDecode(byte[] bytes, int maximumBytes, int maximumRows, out FogMembershipSnapshot? snapshot, out long writes)
    {
        snapshot = null;
        writes = 0;
        const int SealLength = 7 + 64 + 1;

        // Stryker disable once Equality : a slot of exactly this length holds no header line after its seal either
        if (bytes.Length < SealLength + Magic.Length)
        {
            return false;
        }

        ReadOnlySpan<byte> sealedPart = bytes.AsSpan(0, bytes.Length - SealLength);
        string seal = Encoding.ASCII.GetString(bytes, bytes.Length - SealLength, SealLength);
        if (seal != "sha256 " + Convert.ToHexStringLower(SHA256.HashData(sealedPart)) + "\n")
        {
            return false;
        }

        int newline = sealedPart.IndexOf((byte)'\n');

        // Stryker disable once Equality : a header line that is empty splits into one field, which the header check refuses
        if (newline < 0)
        {
            return false;
        }

        string[] fields = Encoding.ASCII.GetString(sealedPart[..newline]).Split(' ');
        if (fields.Length != 8 || fields[0] != Magic ||
            !long.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out long count) ||
            !long.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out long sequence) ||
            !int.TryParse(fields[5], NumberStyles.None, CultureInfo.InvariantCulture, out int metaLength) ||
            !int.TryParse(fields[6], NumberStyles.None, CultureInfo.InvariantCulture, out int rowsLength) ||
            !int.TryParse(fields[7], NumberStyles.None, CultureInfo.InvariantCulture, out int votesLength) ||
            (long)newline + 1 + metaLength + rowsLength + votesLength != sealedPart.Length)
        {
            return false;
        }

        try
        {
            int offset = newline + 1;
            FogMembershipReply meta = FogMembershipCodec.ParseReply(sealedPart.Slice(offset, metaLength), maximumBytes);
            offset += metaLength;
            IReadOnlyList<FogMembershipRow> rows = FogMembershipCodec.ParseRows(sealedPart.Slice(offset, rowsLength), maximumBytes, maximumRows);
            offset += rowsLength;
            IReadOnlyList<FogMembershipVote> votes = FogMembershipCodec.ParseVotes(sealedPart.Slice(offset, votesLength), maximumBytes, maximumRows);
            if (meta.RowCount != rows.Count)
            {
                return false;
            }

            snapshot = new FogMembershipSnapshot(fields[1], fields[2], meta.ControlBoot, meta.TableVersion, meta.TableEtag, sequence, rows, votes);
            writes = count;
            return true;
        }
        catch (FogException)
        {
            return false;
        }
    }
}
