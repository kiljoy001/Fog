using System.Text;
using FsCheck.Xunit;
using NinePSharp.Fog;
using NinePSharp.Fuzzer;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

public sealed class MembershipCodecTests
{
    [Fact]
    public void TheClosedSchemasCarryTheExactNamesAndColumnOrder()
    {
        Assert.StartsWith("schema=fogmemberop-v1\n\tcol=op\n\tcol=service_id\n\tcol=cluster_id\n", Header(FogMembershipCodec.RequestSchema));
        Assert.StartsWith("schema=fogmember-v1\n\tcol=node\n\tcol=node_boot\n\tcol=ip\n\tcol=port\n\tcol=generation\n\tcol=status\n", Header(FogMembershipCodec.RowSchema));
        Assert.StartsWith("schema=fogmembervotes-v1\n\tcol=target_ip\n\tcol=target_port\n\tcol=target_generation\n\tcol=ordinal\n", Header(FogMembershipCodec.VoteSchema));
        Assert.StartsWith("schema=fogmemberreply-v1\n\tcol=op\n\tcol=control_boot\n\tcol=ok\n", Header(FogMembershipCodec.ReplySchema));
    }

    [Fact]
    public void RequestRoundTripsEveryField()
    {
        var request = new FogMembershipRequest(
            FogMembershipOp.Update, "service", "cluster", "boot", true, "::1", 11111, -2, 7, "table-etag", "row-etag", "42");
        Assert.Equal(request, FogMembershipCodec.ParseRequest(FogMembershipCodec.SerializeRequest(request)));
    }

    [Fact]
    public void ARequestOmitsNilOptionalFields()
    {
        var request = new FogMembershipRequest(FogMembershipOp.Init, "service", "cluster", null, false, null, null, null, null, null, null, null);
        string text = Encoding.UTF8.GetString(FogMembershipCodec.SerializeRequest(request));
        Assert.DoesNotContain("control_boot=", text);
        Assert.DoesNotContain("ip=", text);
        Assert.DoesNotContain("table_version=", text);
        Assert.DoesNotContain("before_ticks=", text);
        Assert.Contains("try_init=0", text);
        Assert.Equal(request, FogMembershipCodec.ParseRequest(Encoding.UTF8.GetBytes(text)));
    }

    [Theory]
    [InlineData("join")]
    [InlineData("ReadRow")]
    [InlineData("Init")]
    public void ARequestRejectsAnUnknownOperation(string op)
    {
        var cells = BaseRequest();
        cells["op"] = op;
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRequest(Serialize(FogMembershipCodec.RequestSchema, cells)));
    }

    [Fact]
    public void ARequestRejectsANonCanonicalTryInit()
    {
        var cells = BaseRequest();
        cells["try_init"] = "2";
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRequest(Serialize(FogMembershipCodec.RequestSchema, cells)));
    }

    [Fact]
    public void ARequestRejectsANonCanonicalInteger()
    {
        var cells = BaseRequest();
        cells["port"] = "011111";
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRequest(Serialize(FogMembershipCodec.RequestSchema, cells)));
    }

    [Fact]
    public void ARequestRejectsAnOutOfRangePort()
    {
        foreach (string port in new[] { "0", "65536", "-1" })
        {
            var cells = BaseRequest();
            cells["port"] = port;
            Assert.Throws<FogException>(() => FogMembershipCodec.ParseRequest(Serialize(FogMembershipCodec.RequestSchema, cells)));
        }
    }

    [Fact]
    public void ARequestRejectsANegativeTableVersion()
    {
        var cells = BaseRequest();
        cells["table_version"] = "-1";
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRequest(Serialize(FogMembershipCodec.RequestSchema, cells)));
    }

    [Fact]
    public void ARequestRejectsAnIncompleteTableVersionPair()
    {
        var cells = BaseRequest();
        cells.Remove("table_etag");
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRequest(Serialize(FogMembershipCodec.RequestSchema, cells)));

        cells = BaseRequest();
        cells.Remove("table_version");
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRequest(Serialize(FogMembershipCodec.RequestSchema, cells)));
    }

    [Fact]
    public void RowRoundTripsEveryFieldIncludingNilNames()
    {
        var row = new FogMembershipRow(
            "node",
            new string('a', 64),
            "2001:db8::1",
            11111,
            -4,
            FogMemberStatus.ShuttingDown,
            564,
            null,
            string.Empty,
            "role",
            int.MinValue,
            int.MaxValue,
            "0",
            FogMembershipTime.FormatTicks(FogMembershipTime.MaximumTicks),
            "row-etag");
        var parsed = Assert.Single(FogMembershipCodec.ParseRows(FogMembershipCodec.SerializeRows([row])));
        Assert.Equal(row, parsed);
    }

    [Fact]
    public void RowRejectsAnUnknownStatusName()
    {
        var cells = BaseRow();
        cells["status"] = "active";
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRows(Serialize(FogMembershipCodec.RowSchema, cells)));
    }

    [Theory]
    [InlineData("status", "7")]
    [InlineData("port", "0")]
    [InlineData("port", "65536")]
    [InlineData("proxy_port", "-1")]
    [InlineData("proxy_port", "65536")]
    [InlineData("generation", "+1")]
    [InlineData("update_zone", "01")]
    [InlineData("start_ticks", "3155378976000000000")]
    [InlineData("alive_ticks", "-1")]
    [InlineData("node_boot", "abc")]
    public void RowRejectsAnOutOfRangeOrNonCanonicalField(string column, string value)
    {
        var cells = BaseRow();
        cells[column] = value;
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRows(Serialize(FogMembershipCodec.RowSchema, cells)));
    }

    [Fact]
    public void RowRejectsAnOverlongNode()
    {
        var cells = BaseRow();
        cells["node"] = new string('n', 65);
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRows(Serialize(FogMembershipCodec.RowSchema, cells)));
    }

    [Fact]
    public void VoteRoundTrips()
    {
        var vote = new FogMembershipVote("127.0.0.1", 11111, 2, 0, "::1", 22222, -1, "12345");
        Assert.Equal(vote, Assert.Single(FogMembershipCodec.ParseVotes(FogMembershipCodec.SerializeVotes([vote]))));
    }

    [Fact]
    public void VotesRejectAGapOrRestartForOneTarget()
    {
        var zero = BaseVote();
        var two = BaseVote();
        two["ordinal"] = "2";
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseVotes(Serialize(FogMembershipCodec.VoteSchema, zero, two)));

        var other = BaseVote();
        other["target_port"] = "22222";
        other["ordinal"] = "0";
        Assert.Equal(2, FogMembershipCodec.ParseVotes(Serialize(FogMembershipCodec.VoteSchema, zero, other)).Count);
    }

    [Fact]
    public void ReplyRoundTripsWithAndWithoutAnError()
    {
        var ok = new FogMembershipReply(FogMembershipOp.Insert, "boot", true, null, 3, "table-etag", 0);
        Assert.Equal(ok, FogMembershipCodec.ParseReply(FogMembershipCodec.SerializeReply(ok)));
        var failed = new FogMembershipReply(FogMembershipOp.Update, "boot", false, "conflict", 3, "table-etag", 0);
        Assert.Equal(failed, FogMembershipCodec.ParseReply(FogMembershipCodec.SerializeReply(failed)));
    }

    [Fact]
    public void ReplyRejectsANonBooleanOk()
    {
        var cells = BaseReply();
        cells["ok"] = "yes";
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseReply(Serialize(FogMembershipCodec.ReplySchema, cells)));
    }

    [Fact]
    public void BoundsRejectOversizedBytesAndRowCounts()
    {
        var row = BaseRow();
        byte[] bytes = Serialize(FogMembershipCodec.RowSchema, row);
        Assert.Throws<FogException>(() => FogMembershipCodec.ParseRows(bytes, bytes.Length - 1, 16));
        Assert.Throws<ArgumentOutOfRangeException>(() => FogMembershipCodec.ParseRows(bytes, FogMembershipCodec.DefaultMaximumBytes, 0));
        Assert.Throws<FogException>(() => FogMembershipCodec.SerializeRows([], 8));
    }

    [Fact]
    public void TimeFormattingNormalizesUtcAndLocalAndRejectsUnspecifiedNonZero()
    {
        var utc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        Assert.Equal(utc, FogMembershipTime.Parse(FogMembershipTime.Format(utc)));

        var local = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Local);
        Assert.Equal(local.ToUniversalTime(), FogMembershipTime.Parse(FogMembershipTime.Format(local)));

        Assert.Equal("0", FogMembershipTime.Format(default));
        Assert.Throws<FogException>(() => FogMembershipTime.Format(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified)));
        Assert.Throws<FogException>(() => FogMembershipTime.ParseTicks("01"));
        Assert.Throws<FogException>(() => FogMembershipTime.ParseTicks("-1"));
        Assert.Throws<FogException>(() => FogMembershipTime.ParseTicks("3155378976000000000"));
    }

    [Property(MaxTest = 500)]
    public void ArbitraryBytesAreRejectedOrRoundTrip(byte[] bytes) => FogMembershipFuzz.Run(bytes);

    private static string Header(FogRecordSchema schema) => Encoding.UTF8.GetString(schema.Serialize([], FogMembershipCodec.DefaultMaximumBytes, 1));

    private static byte[] Serialize(FogRecordSchema schema, params Dictionary<string, string?>[] rows) =>
        schema.Serialize(rows, FogMembershipCodec.DefaultMaximumBytes, FogMembershipCodec.DefaultMaximumRows);

    private static Dictionary<string, string?> BaseRequest() => new(StringComparer.Ordinal)
    {
        ["op"] = "insert",
        ["service_id"] = "service",
        ["cluster_id"] = "cluster",
        ["control_boot"] = "boot",
        ["try_init"] = "0",
        ["ip"] = "127.0.0.1",
        ["port"] = "11111",
        ["generation"] = "1",
        ["table_version"] = "2",
        ["table_etag"] = "table-etag",
        ["row_etag"] = "row-etag",
        ["before_ticks"] = "123",
    };

    private static Dictionary<string, string?> BaseRow() => new(StringComparer.Ordinal)
    {
        ["node"] = "node",
        ["node_boot"] = new string('a', 64),
        ["ip"] = "127.0.0.1",
        ["port"] = "11111",
        ["generation"] = "1",
        ["status"] = "Joining",
        ["proxy_port"] = "0",
        ["update_zone"] = "0",
        ["fault_zone"] = "0",
        ["start_ticks"] = "0",
        ["alive_ticks"] = "0",
    };

    private static Dictionary<string, string?> BaseVote() => new(StringComparer.Ordinal)
    {
        ["target_ip"] = "127.0.0.1",
        ["target_port"] = "11111",
        ["target_generation"] = "1",
        ["ordinal"] = "0",
        ["suspector_ip"] = "127.0.0.1",
        ["suspector_port"] = "22222",
        ["suspector_generation"] = "2",
        ["vote_ticks"] = "0",
    };

    private static Dictionary<string, string?> BaseReply() => new(StringComparer.Ordinal)
    {
        ["op"] = "read-all",
        ["control_boot"] = "boot",
        ["ok"] = "1",
        ["table_version"] = "3",
        ["table_etag"] = "table-etag",
        ["row_count"] = "0",
    };
}
