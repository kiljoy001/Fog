using System.Globalization;
using System.Net;
using System.Text;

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

    public static byte[] SerializeRequest(FogMembershipRequest request, int maxBytes = DefaultMaximumBytes)
    {
        ArgumentNullException.ThrowIfNull(request);
        var cells = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["op"] = OpName(request.Op),
            ["service_id"] = Identifier(request.ServiceId),
            ["cluster_id"] = Identifier(request.ClusterId),
            ["try_init"] = request.TryInit ? "1" : "0",
        };

        if (request.ControlBoot is not null)
        {
            cells["control_boot"] = Etag(request.ControlBoot);
        }

        if (request.Ip is not null || request.Port is not null || request.Generation is not null)
        {
            if (request.Ip is null || request.Port is null || request.Generation is null)
            {
                throw Invalid();
            }

            cells["ip"] = Ip(request.Ip);
            cells["port"] = Integer(Port(request.Port.Value));
            cells["generation"] = Integer(request.Generation.Value);
        }

        if (request.TableVersion is not null || request.TableEtag is not null)
        {
            if (request.TableVersion is null || request.TableEtag is null)
            {
                throw Invalid();
            }

            cells["table_version"] = Integer(NonNegative(request.TableVersion.Value));
            cells["table_etag"] = Etag(request.TableEtag);
        }

        if (request.RowEtag is not null)
        {
            cells["row_etag"] = Etag(request.RowEtag);
        }

        if (request.BeforeTicks is not null)
        {
            cells["before_ticks"] = Ticks(request.BeforeTicks);
        }

        return RequestSchema.Serialize([cells], maxBytes, 1);
    }

    public static FogMembershipRequest ParseRequest(ReadOnlySpan<byte> bytes, int maxBytes = DefaultMaximumBytes)
    {
        IReadOnlyList<IReadOnlyDictionary<string, string?>> rows = RequestSchema.Parse(bytes, maxBytes, 1);
        if (rows.Count != 1)
        {
            throw Invalid();
        }

        IReadOnlyDictionary<string, string?> row = rows[0];
        if (row["ip"] is null && (row["port"] is not null || row["generation"] is not null))
        {
            throw Invalid();
        }

        if ((row["table_version"] is null) != (row["table_etag"] is null))
        {
            throw Invalid();
        }

        string? ip = row["ip"];
        int? port = ip is null ? null : Port(Required(row, "port"));
        int? generation = ip is null ? null : IntegerValue(Required(row, "generation"));
        int? tableVersion = row["table_version"] is null ? null : NonNegative(Required(row, "table_version"));
        return new FogMembershipRequest(
            ParseOp(Required(row, "op")),
            Identifier(Required(row, "service_id")),
            Identifier(Required(row, "cluster_id")),
            row["control_boot"] is null ? null : Etag(row["control_boot"]!),
            Boolean(Required(row, "try_init")),
            ip is null ? null : Ip(ip),
            port,
            generation,
            tableVersion,
            row["table_etag"] is null ? null : Etag(row["table_etag"]!),
            row["row_etag"] is null ? null : Etag(row["row_etag"]!),
            row["before_ticks"] is null ? null : Ticks(row["before_ticks"]!));
    }

    public static byte[] SerializeRows(IEnumerable<FogMembershipRow> rows, int maxBytes = DefaultMaximumBytes, int maxRows = DefaultMaximumRows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var table = new List<Dictionary<string, string?>>();
        foreach (FogMembershipRow row in rows)
        {
            ArgumentNullException.ThrowIfNull(row);
            var cells = new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["node"] = Identifier(row.Node),
                ["node_boot"] = Boot(row.NodeBoot),
                ["ip"] = Ip(row.Ip),
                ["port"] = Integer(Port(row.Port)),
                ["generation"] = Integer(row.Generation),
                ["status"] = StatusName(row.Status),
                ["proxy_port"] = Integer(ProxyPort(row.ProxyPort)),
                ["update_zone"] = Integer(row.UpdateZone),
                ["fault_zone"] = Integer(row.FaultZone),
                ["start_ticks"] = Ticks(row.StartTicks),
                ["alive_ticks"] = Ticks(row.AliveTicks),
            };

            if (row.HostName is not null)
            {
                cells["host_name"] = Name(row.HostName);
            }

            if (row.SiloName is not null)
            {
                cells["silo_name"] = Name(row.SiloName);
            }

            if (row.RoleName is not null)
            {
                cells["role_name"] = Name(row.RoleName);
            }

            if (row.RowEtag is not null)
            {
                cells["row_etag"] = Etag(row.RowEtag);
            }

            table.Add(cells);
        }

        return RowSchema.Serialize(table, maxBytes, maxRows);
    }

    public static IReadOnlyList<FogMembershipRow> ParseRows(ReadOnlySpan<byte> bytes, int maxBytes = DefaultMaximumBytes, int maxRows = DefaultMaximumRows)
    {
        IReadOnlyList<IReadOnlyDictionary<string, string?>> rows = RowSchema.Parse(bytes, maxBytes, maxRows);
        var result = new List<FogMembershipRow>(rows.Count);
        foreach (IReadOnlyDictionary<string, string?> row in rows)
        {
            result.Add(new FogMembershipRow(
                Identifier(Required(row, "node")),
                Boot(Required(row, "node_boot")),
                Ip(Required(row, "ip")),
                Port(Required(row, "port")),
                IntegerValue(Required(row, "generation")),
                ParseStatus(Required(row, "status")),
                ProxyPort(Required(row, "proxy_port")),
                row["host_name"] is null ? null : Name(row["host_name"]!),
                row["silo_name"] is null ? null : Name(row["silo_name"]!),
                row["role_name"] is null ? null : Name(row["role_name"]!),
                IntegerValue(Required(row, "update_zone")),
                IntegerValue(Required(row, "fault_zone")),
                Ticks(Required(row, "start_ticks")),
                Ticks(Required(row, "alive_ticks")),
                row["row_etag"] is null ? null : Etag(row["row_etag"]!)));
        }

        return result.AsReadOnly();
    }

    public static byte[] SerializeVotes(IEnumerable<FogMembershipVote> votes, int maxBytes = DefaultMaximumBytes, int maxRows = DefaultMaximumRows)
    {
        ArgumentNullException.ThrowIfNull(votes);
        var ordered = Ordered(votes);
        var table = new List<Dictionary<string, string?>>(ordered.Count);
        foreach (FogMembershipVote vote in ordered)
        {
            table.Add(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["target_ip"] = Ip(vote.TargetIp),
                ["target_port"] = Integer(Port(vote.TargetPort)),
                ["target_generation"] = Integer(vote.TargetGeneration),
                ["ordinal"] = Integer(NonNegative(vote.Ordinal)),
                ["suspector_ip"] = Ip(vote.SuspectorIp),
                ["suspector_port"] = Integer(Port(vote.SuspectorPort)),
                ["suspector_generation"] = Integer(vote.SuspectorGeneration),
                ["vote_ticks"] = Ticks(vote.VoteTicks),
            });
        }

        return VoteSchema.Serialize(table, maxBytes, maxRows);
    }

    public static IReadOnlyList<FogMembershipVote> ParseVotes(ReadOnlySpan<byte> bytes, int maxBytes = DefaultMaximumBytes, int maxRows = DefaultMaximumRows)
    {
        IReadOnlyList<IReadOnlyDictionary<string, string?>> rows = VoteSchema.Parse(bytes, maxBytes, maxRows);
        var result = new List<FogMembershipVote>(rows.Count);
        foreach (IReadOnlyDictionary<string, string?> row in rows)
        {
            result.Add(new FogMembershipVote(
                Ip(Required(row, "target_ip")),
                Port(Required(row, "target_port")),
                IntegerValue(Required(row, "target_generation")),
                NonNegative(Required(row, "ordinal")),
                Ip(Required(row, "suspector_ip")),
                Port(Required(row, "suspector_port")),
                IntegerValue(Required(row, "suspector_generation")),
                Ticks(Required(row, "vote_ticks"))));
        }

        return Ordered(result);
    }

    public static byte[] SerializeReply(FogMembershipReply reply, int maxBytes = DefaultMaximumBytes)
    {
        ArgumentNullException.ThrowIfNull(reply);
        var cells = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["op"] = OpName(reply.Op),
            ["control_boot"] = Etag(reply.ControlBoot),
            ["ok"] = reply.Ok ? "1" : "0",
            ["table_version"] = Integer(NonNegative(reply.TableVersion)),
            ["table_etag"] = Etag(reply.TableEtag),
            ["row_count"] = Integer(NonNegative(reply.RowCount)),
        };
        if (reply.Error is not null)
        {
            cells["error"] = Name(reply.Error);
        }

        return ReplySchema.Serialize([cells], maxBytes, 1);
    }

    public static FogMembershipReply ParseReply(ReadOnlySpan<byte> bytes, int maxBytes = DefaultMaximumBytes)
    {
        IReadOnlyList<IReadOnlyDictionary<string, string?>> rows = ReplySchema.Parse(bytes, maxBytes, 1);
        if (rows.Count != 1)
        {
            throw Invalid();
        }

        IReadOnlyDictionary<string, string?> row = rows[0];
        return new FogMembershipReply(
            ParseOp(Required(row, "op")),
            Etag(Required(row, "control_boot")),
            Boolean(Required(row, "ok")),
            row["error"] is null ? null : Name(row["error"]!),
            NonNegative(Required(row, "table_version")),
            Etag(Required(row, "table_etag")),
            NonNegative(Required(row, "row_count")));
    }

    private static string OpName(FogMembershipOp op) => op switch
    {
        FogMembershipOp.Init => "init",
        FogMembershipOp.ReadRow => "read-row",
        FogMembershipOp.ReadAll => "read-all",
        FogMembershipOp.Insert => "insert",
        FogMembershipOp.Update => "update",
        FogMembershipOp.Alive => "alive",
        FogMembershipOp.Cleanup => "cleanup",
        FogMembershipOp.DeleteAll => "delete-all",
        _ => throw Invalid(),
    };

    private static FogMembershipOp ParseOp(string text) => text switch
    {
        "init" => FogMembershipOp.Init,
        "read-row" => FogMembershipOp.ReadRow,
        "read-all" => FogMembershipOp.ReadAll,
        "insert" => FogMembershipOp.Insert,
        "update" => FogMembershipOp.Update,
        "alive" => FogMembershipOp.Alive,
        "cleanup" => FogMembershipOp.Cleanup,
        "delete-all" => FogMembershipOp.DeleteAll,
        _ => throw Invalid(),
    };

    private static string StatusName(FogMemberStatus status) => status switch
    {
        FogMemberStatus.None => "None",
        FogMemberStatus.Created => "Created",
        FogMemberStatus.Joining => "Joining",
        FogMemberStatus.Active => "Active",
        FogMemberStatus.ShuttingDown => "ShuttingDown",
        FogMemberStatus.Stopping => "Stopping",
        FogMemberStatus.Dead => "Dead",
        _ => throw Invalid(),
    };

    private static FogMemberStatus ParseStatus(string text) => text switch
    {
        "None" => FogMemberStatus.None,
        "Created" => FogMemberStatus.Created,
        "Joining" => FogMemberStatus.Joining,
        "Active" => FogMemberStatus.Active,
        "ShuttingDown" => FogMemberStatus.ShuttingDown,
        "Stopping" => FogMemberStatus.Stopping,
        "Dead" => FogMemberStatus.Dead,
        _ => throw Invalid(),
    };

    private static IReadOnlyList<FogMembershipVote> Ordered(IEnumerable<FogMembershipVote> votes)
    {
        ArgumentNullException.ThrowIfNull(votes);
        var list = votes.ToList();
        foreach (var target in list.GroupBy(vote => (vote.TargetIp, vote.TargetPort, vote.TargetGeneration)))
        {
            int expected = 0;
            foreach (FogMembershipVote vote in target.OrderBy(vote => vote.Ordinal))
            {
                if (vote.Ordinal != expected++)
                {
                    throw Invalid();
                }
            }
        }

        return list.AsReadOnly();
    }

    private static string Required(IReadOnlyDictionary<string, string?> row, string column) =>
        row[column] is { Length: > 0 } value ? value : throw Invalid();

    private static string Identifier(string text)
    {
        if (text.Length is < 1 or > 64 || text is "." or ".." ||
            text.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-')))
        {
            throw Invalid();
        }

        return text;
    }

    private static string Ip(string text)
    {
        if (text.Length == 0 || text.Contains('%') ||
            !IPAddress.TryParse(text, out IPAddress? address) || address.ToString() != text)
        {
            throw Invalid();
        }

        return text;
    }

    private static string Boot(string text)
    {
        if (text.Length != 64 || text.Any(character => character is not (>= '0' and <= '9' or >= 'a' and <= 'f')))
        {
            throw Invalid();
        }

        return text;
    }

    private static string Etag(string text)
    {
        if (text.Length is < 1 or > 128 || text.Any(character => character is < '!' or > '~'))
        {
            throw Invalid();
        }

        return text;
    }

    private static string Name(string text)
    {
        if (text.Contains('\0') || Encoding.UTF8.GetByteCount(text) > 256)
        {
            throw Invalid();
        }

        return text;
    }

    private static string Ticks(string text)
    {
        _ = FogMembershipTime.ParseTicks(text);
        return text;
    }

    private static bool Boolean(string text) => text switch
    {
        "0" => false,
        "1" => true,
        _ => throw Invalid(),
    };

    private static int IntegerValue(string text)
    {
        if (!int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value) ||
            value.ToString(CultureInfo.InvariantCulture) != text)
        {
            throw Invalid();
        }

        return value;
    }

    private static int NonNegative(string text) => NonNegative(IntegerValue(text));

    private static int NonNegative(int value) => value >= 0 ? value : throw Invalid();

    private static int Port(string text) => Port(IntegerValue(text));

    private static int Port(int value) => value is >= 1 and <= 65535 ? value : throw Invalid();

    private static int ProxyPort(string text) => ProxyPort(IntegerValue(text));

    private static int ProxyPort(int value) => value is >= 0 and <= 65535 ? value : throw Invalid();

    private static string Integer(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static FogException Invalid() => new("invalid-request");
}
