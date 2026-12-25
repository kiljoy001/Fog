using NinePSharp.Fog.Server;

namespace NinePSharp.Fog.Membership;

/// <summary>The control host's table: each operation is one bounded 9P transaction.</summary>
public sealed class FogMembershipControlExecutor : IFogMembershipExecutor
{
    private readonly FogTransactionClient client;
    private readonly FogMembershipOptions options;

    public FogMembershipControlExecutor(FogTransactionClient client, FogMembershipOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        this.client = client;
        this.options = options;
    }

    public async Task<FogMembershipResult> ExecuteAsync(
        FogMembershipRequest request,
        IReadOnlyList<FogMembershipRow>? entry,
        IReadOnlyList<FogMembershipVote>? votes,
        bool read,
        CancellationToken cancellationToken)
    {
        // Stryker disable once Statement : SerializeRequest refuses a null request with the same ArgumentNullException
        ArgumentNullException.ThrowIfNull(request);
        var inputs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["request"] = FogMembershipCodec.SerializeRequest(request, options.MaximumBytes),
        };
        if (entry is not null)
        {
            inputs["entry"] = FogMembershipCodec.SerializeRows(entry, options.MaximumBytes, options.MaximumRows);
        }

        if (votes is not null)
        {
            inputs["votes"] = FogMembershipCodec.SerializeVotes(votes, options.MaximumBytes, options.MaximumRows);
        }

        string[] outputs = read ? ["reply", "entries", "suspects"] : ["reply"];
        IReadOnlyDictionary<string, byte[]> result = await client.ExecuteAsync(
            FogMembershipOptions.ServiceName,
            inputs,
            outputs,
            cancellationToken).ConfigureAwait(false);
        FogMembershipReply reply = FogMembershipCodec.ParseReply(result["reply"], options.MaximumBytes);
        IReadOnlyList<FogMembershipRow> entries = read
            ? FogMembershipCodec.ParseRows(result["entries"], options.MaximumBytes, options.MaximumRows)
            : [];
        IReadOnlyList<FogMembershipVote> suspects = read
            ? FogMembershipCodec.ParseVotes(result["suspects"], options.MaximumBytes, options.MaximumRows)
            : [];

        // Stryker disable once Boolean : the control host keeps its own table; the table reads no Changed, only the file executor saves on it
        return new FogMembershipResult(reply, entries, suspects, false);
    }
}
