namespace NinePSharp.Fog;

/// <summary>
/// The closed plain-cell codecs for the four membership records. Every parser is bounded and
/// rejects anything the writer would not produce; no method performs file or network IO.
/// </summary>
public static class FogMembershipCodec
{
    public const int DefaultMaximumBytes = 65536;
    public const int DefaultMaximumRows = 4096;

    public static FogRecordSchema RequestSchema { get; } = new(
        "fogmemberop-v1",
        ["op", "service_id", "cluster_id", "control_boot", "try_init", "ip", "port", "generation", "table_version", "table_etag", "row_etag", "before_ticks"],
        ["op", "service_id", "cluster_id", "try_init"],
        ["op"]);

    public static FogRecordSchema RowSchema { get; } = new(
        "fogmember-v1",
        ["node", "node_boot", "ip", "port", "generation", "status", "proxy_port", "host_name", "silo_name", "role_name", "update_zone", "fault_zone", "start_ticks", "alive_ticks", "row_etag"],
        ["node", "node_boot", "ip", "port", "generation", "status", "proxy_port", "update_zone", "fault_zone", "start_ticks", "alive_ticks"],
        ["ip", "port", "generation"]);

    public static FogRecordSchema VoteSchema { get; } = new(
        "fogmembervotes-v1",
        ["target_ip", "target_port", "target_generation", "ordinal", "suspector_ip", "suspector_port", "suspector_generation", "vote_ticks"],
        ["target_ip", "target_port", "target_generation", "ordinal", "suspector_ip", "suspector_port", "suspector_generation", "vote_ticks"],
        ["target_ip", "target_port", "target_generation", "ordinal"]);

    public static FogRecordSchema ReplySchema { get; } = new(
        "fogmemberreply-v1",
        ["op", "control_boot", "ok", "error", "table_version", "table_etag", "row_count"],
        ["op", "control_boot", "ok", "table_version", "table_etag", "row_count"],
        ["op"]);

    public static byte[] SerializeRequest(FogMembershipRequest request, int maxBytes = DefaultMaximumBytes) =>
        throw new NotImplementedException();

    public static FogMembershipRequest ParseRequest(ReadOnlySpan<byte> bytes, int maxBytes = DefaultMaximumBytes) =>
        throw new NotImplementedException();

    public static byte[] SerializeRows(IEnumerable<FogMembershipRow> rows, int maxBytes = DefaultMaximumBytes, int maxRows = DefaultMaximumRows) =>
        throw new NotImplementedException();

    public static IReadOnlyList<FogMembershipRow> ParseRows(ReadOnlySpan<byte> bytes, int maxBytes = DefaultMaximumBytes, int maxRows = DefaultMaximumRows) =>
        throw new NotImplementedException();

    public static byte[] SerializeVotes(IEnumerable<FogMembershipVote> votes, int maxBytes = DefaultMaximumBytes, int maxRows = DefaultMaximumRows) =>
        throw new NotImplementedException();

    public static IReadOnlyList<FogMembershipVote> ParseVotes(ReadOnlySpan<byte> bytes, int maxBytes = DefaultMaximumBytes, int maxRows = DefaultMaximumRows) =>
        throw new NotImplementedException();

    public static byte[] SerializeReply(FogMembershipReply reply, int maxBytes = DefaultMaximumBytes) =>
        throw new NotImplementedException();

    public static FogMembershipReply ParseReply(ReadOnlySpan<byte> bytes, int maxBytes = DefaultMaximumBytes) =>
        throw new NotImplementedException();
}
