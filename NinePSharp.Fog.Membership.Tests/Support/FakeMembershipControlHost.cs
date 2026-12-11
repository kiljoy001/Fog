using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging.Abstractions;
using NinePSharp.Fog;
using NinePSharp.Fog.Server;

namespace NinePSharp.Fog.Membership.Tests.Support;

/// <summary>
/// An in-process control host that serves the real <c>fogmember-v1</c> semantics over a real
/// loopback TLS 9P listener. It is a reference implementation for the adapter tests only; the
/// production control-host service is a later slice.
/// </summary>
internal sealed class FakeMembershipControlHost : IAsyncDisposable
{
    internal const string ServiceId = "fog-test";
    internal const string ClusterId = "cluster-test";
    internal const int MaximumBytes = 65536;
    internal const int MaximumRows = 4096;

    private readonly object gate = new();
    private readonly Dictionary<string, RowState> rows = new(StringComparer.Ordinal);
    private readonly string boot = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
    private readonly X509Certificate2 serverCertificate;
    private readonly X509Certificate2 nodeCertificate;
    private readonly FogNodePolicy policy;
    private readonly FogNinePDispatcher dispatcher;
    private readonly FogNodeListener listener;
    private int version;
    private long sequence;
    private string tableEtag;

    internal FakeMembershipControlHost()
    {
        tableEtag = NextEtag();
        serverCertificate = Certificate("control.test");
        nodeCertificate = Certificate("worker.test");
        policy = new FogNodePolicy(
            1,
            [new("worker", new string('1', 64), FogNodePolicy.SpkiPin(nodeCertificate), "worker.test")]);
        var limits = new FogTransactionLimits(16, 16, 262144, 262144, 4L << 20, 8, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2));
        var store = new FogTransactionStore(limits, policy.IsCurrentOwner);
        var service = new FogTransactionService(
            FogMembershipOptions.ServiceName,
            store,
            new HashSet<string> { "request", "entry", "votes" },
            new HashSet<string> { "reply", "entries", "suspects" },
            (principal, id, cancellation) => store.CommitAsync(principal.Owner, id, inputs => Plan(inputs), cancellation));
        dispatcher = new FogNinePDispatcher(
            new FogTransactionFileTree([service]),
            policy,
            new FogNinePLimits(4, 32, 8, 1 << 20, 1 << 20, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1)));
        listener = new FogNodeListener(
            new IPEndPoint(IPAddress.Loopback, 0),
            serverCertificate,
            policy,
            dispatcher,
            NullLogger.Instance,
            8,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMilliseconds(500));
        listener.Start();
    }

    public int Version
    {
        get
        {
            lock (gate)
            {
                return version;
            }
        }
    }

    public string TableEtag
    {
        get
        {
            lock (gate)
            {
                return tableEtag;
            }
        }
    }

    public int Count
    {
        get
        {
            lock (gate)
            {
                return rows.Count;
            }
        }
    }

    public FogTransactionClient Client => new(Connect, "worker", 4096, 1 << 20, TimeSpan.FromSeconds(15));

    public Func<CancellationToken, Task<Stream>> Connect => async cancellation => await FogTlsClient.ConnectAsync(
        listener.LocalEndpoint,
        "control.test",
        FogNodePolicy.SpkiPin(serverCertificate),
        nodeCertificate,
        cancellation);

    public bool LastTryInit { get; private set; }

    public bool CorruptOp { get; set; }

    public bool CorruptRowCount { get; set; }

    public (FogMembershipOp Op, string? Error)? ForcedFailure { get; set; }

    public bool CorruptReadRowCount { get; set; }

    public bool CorruptRowEtag { get; set; }

    public async ValueTask DisposeAsync()
    {
        await listener.DisposeAsync();
        await dispatcher.CloseSessionAsync("s");
        serverCertificate.Dispose();
        nodeCertificate.Dispose();
    }

    /// <summary>Inserts a row without going through admission, for read/cleanup/gateway fixtures.</summary>
    internal void Seed(FogMembershipRow row, params FogMembershipVote[] votes)
    {
        lock (gate)
        {
            var stored = row with { RowEtag = NextEtag() };
            rows.Add(Key(stored.Ip, stored.Port, stored.Generation), new RowState(stored, [.. votes]));
        }
    }

    private static string Key(string ip, int port, int generation) =>
        ip + ":" + port.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + generation.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool Address(FogMembershipRequest request, out string key)
    {
        key = string.Empty;
        if (request.Ip is null || request.Port is null || request.Generation is null)
        {
            return false;
        }

        key = Key(request.Ip, request.Port.Value, request.Generation.Value);
        return true;
    }

    private static bool Matches(FogMembershipRequest request, FogMembershipRow row) =>
        request.Ip == row.Ip && request.Port == row.Port && request.Generation == row.Generation;

    private static X509Certificate2 Certificate(string name)
    {
        using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(name);
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
    }

    private FogCommitPlan Plan(IReadOnlyDictionary<string, ReadOnlyMemory<byte>> inputs)
    {
        FogMembershipRequest request = FogMembershipCodec.ParseRequest(inputs["request"].Span, MaximumBytes);
        IReadOnlyList<FogMembershipRow> entry = inputs.ContainsKey("entry")
            ? FogMembershipCodec.ParseRows(inputs["entry"].Span, MaximumBytes, MaximumRows)
            : [];
        IReadOnlyList<FogMembershipVote> suspects = inputs.ContainsKey("votes")
            ? FogMembershipCodec.ParseVotes(inputs["votes"].Span, MaximumBytes, MaximumRows)
            : [];

        (FogMembershipReply reply, IReadOnlyList<FogMembershipRow> entries, IReadOnlyList<FogMembershipVote> votes) = Apply(request, entry, suspects);
        if (ForcedFailure is { } failure && failure.Op == request.Op)
        {
            reply = reply with { Ok = false, Error = failure.Error };
        }

        if (CorruptReadRowCount && request.Op == FogMembershipOp.ReadRow && entries.Count == 1)
        {
            entries = [entries[0], entries[0] with { Port = entries[0].Port + 1 }];
            reply = reply with { RowCount = 2 };
        }

        if (CorruptRowEtag)
        {
            entries = [.. entries.Select(row => row with { RowEtag = null })];
        }

        if (CorruptOp)
        {
            reply = reply with { Op = reply.Op == FogMembershipOp.ReadAll ? FogMembershipOp.Init : FogMembershipOp.ReadAll };
        }

        if (CorruptRowCount)
        {
            reply = reply with { RowCount = reply.RowCount + 1 };
        }

        var outputs = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["reply"] = FogMembershipCodec.SerializeReply(reply, MaximumBytes),
        };
        if (request.Op is FogMembershipOp.ReadRow or FogMembershipOp.ReadAll)
        {
            outputs["entries"] = FogMembershipCodec.SerializeRows(entries, MaximumBytes, MaximumRows);
            outputs["suspects"] = FogMembershipCodec.SerializeVotes(votes, MaximumBytes, MaximumRows);
        }

        return new FogCommitPlan(outputs, () => Task.CompletedTask);
    }

    private (FogMembershipReply Reply, IReadOnlyList<FogMembershipRow> Entries, IReadOnlyList<FogMembershipVote> Votes) Apply(
        FogMembershipRequest request,
        IReadOnlyList<FogMembershipRow> entry,
        IReadOnlyList<FogMembershipVote> suspects)
    {
        lock (gate)
        {
            if (!string.Equals(request.ServiceId, ServiceId, StringComparison.Ordinal) ||
                !string.Equals(request.ClusterId, ClusterId, StringComparison.Ordinal))
            {
                return (Failure(request, "cluster"), [], []);
            }

            if (request.Op == FogMembershipOp.Init)
            {
                LastTryInit = request.TryInit;
                return (new FogMembershipReply(request.Op, boot, true, null, version, tableEtag, 0), [], []);
            }

            if (!string.Equals(request.ControlBoot, boot, StringComparison.Ordinal))
            {
                return (Failure(request, "boot"), [], []);
            }

            return request.Op switch
            {
                FogMembershipOp.ReadRow => ReadRow(request),
                FogMembershipOp.ReadAll => ReadAll(request),
                FogMembershipOp.Insert => Insert(request, entry, suspects),
                FogMembershipOp.Update => Update(request, entry, suspects),
                FogMembershipOp.Alive => Alive(request, entry),
                FogMembershipOp.Cleanup => Cleanup(request),
                FogMembershipOp.DeleteAll => DeleteAll(request),
                _ => (Failure(request, "invalid"), [], []),
            };
        }
    }

    private (FogMembershipReply Reply, IReadOnlyList<FogMembershipRow> Entries, IReadOnlyList<FogMembershipVote> Votes) ReadRow(FogMembershipRequest request)
    {
        if (!Address(request, out string key))
        {
            return (Failure(request, "invalid"), [], []);
        }

        if (!rows.TryGetValue(key, out RowState? state))
        {
            return (Success(request, 0), [], []);
        }

        return (Success(request, 1), [state.Row], [.. state.Votes]);
    }

    private (FogMembershipReply Reply, IReadOnlyList<FogMembershipRow> Entries, IReadOnlyList<FogMembershipVote> Votes) ReadAll(FogMembershipRequest request) =>
        (Success(request, rows.Count),
            [.. rows.Values.Select(state => state.Row)],
            [.. rows.Values.SelectMany(state => state.Votes)
                .OrderBy(vote => vote.TargetIp, StringComparer.Ordinal)
                .ThenBy(vote => vote.TargetPort)
                .ThenBy(vote => vote.TargetGeneration)
                .ThenBy(vote => vote.Ordinal)]);

    private (FogMembershipReply Reply, IReadOnlyList<FogMembershipRow> Entries, IReadOnlyList<FogMembershipVote> Votes) Insert(
        FogMembershipRequest request,
        IReadOnlyList<FogMembershipRow> entry,
        IReadOnlyList<FogMembershipVote> suspects)
    {
        if (!Address(request, out string key) || entry.Count != 1 || !Matches(request, entry[0]))
        {
            return (Failure(request, "invalid"), [], []);
        }

        if (request.TableVersion != version + 1 || !string.Equals(request.TableEtag, tableEtag, StringComparison.Ordinal))
        {
            return (Failure(request, "conflict"), [], []);
        }

        if (rows.ContainsKey(key))
        {
            return (Failure(request, "conflict"), [], []);
        }

        var stored = entry[0] with { RowEtag = NextEtag() };
        rows.Add(key, new RowState(stored, [.. suspects]));
        version++;
        tableEtag = NextEtag();
        return (Success(request, 0), [], []);
    }

    private (FogMembershipReply Reply, IReadOnlyList<FogMembershipRow> Entries, IReadOnlyList<FogMembershipVote> Votes) Update(
        FogMembershipRequest request,
        IReadOnlyList<FogMembershipRow> entry,
        IReadOnlyList<FogMembershipVote> suspects)
    {
        if (!Address(request, out string key) || entry.Count != 1 || !Matches(request, entry[0]))
        {
            return (Failure(request, "invalid"), [], []);
        }

        if (!rows.TryGetValue(key, out RowState? current))
        {
            return (Failure(request, "conflict"), [], []);
        }

        if (!string.Equals(request.RowEtag, current.Row.RowEtag, StringComparison.Ordinal) ||
            request.TableVersion != version + 1 ||
            !string.Equals(request.TableEtag, tableEtag, StringComparison.Ordinal))
        {
            return (Failure(request, "conflict"), [], []);
        }

        var stored = entry[0] with { RowEtag = NextEtag() };
        rows[key] = new RowState(stored, [.. suspects]);
        version++;
        tableEtag = NextEtag();
        return (Success(request, 0), [], []);
    }

    private (FogMembershipReply Reply, IReadOnlyList<FogMembershipRow> Entries, IReadOnlyList<FogMembershipVote> Votes) Alive(
        FogMembershipRequest request,
        IReadOnlyList<FogMembershipRow> entry)
    {
        if (!Address(request, out string key) || entry.Count != 1 || !Matches(request, entry[0]))
        {
            return (Failure(request, "invalid"), [], []);
        }

        if (rows.TryGetValue(key, out RowState? current))
        {
            long alive = Math.Max(FogMembershipTime.ParseTicks(current.Row.AliveTicks), FogMembershipTime.ParseTicks(entry[0].AliveTicks));
            rows[key] = current with { Row = current.Row with { AliveTicks = FogMembershipTime.FormatTicks(alive) } };
        }

        return (Success(request, 0), [], []);
    }

    private (FogMembershipReply Reply, IReadOnlyList<FogMembershipRow> Entries, IReadOnlyList<FogMembershipVote> Votes) Cleanup(FogMembershipRequest request)
    {
        if (request.BeforeTicks is null)
        {
            return (Failure(request, "invalid"), [], []);
        }

        long cutoff = FogMembershipTime.ParseTicks(request.BeforeTicks);
        var remove = rows.Where(pair =>
            pair.Value.Row.Status == FogMemberStatus.Dead &&
            Math.Max(
                Math.Max(FogMembershipTime.ParseTicks(pair.Value.Row.StartTicks), FogMembershipTime.ParseTicks(pair.Value.Row.AliveTicks)),
                pair.Value.Votes.Count == 0 ? 0 : pair.Value.Votes.Max(vote => FogMembershipTime.ParseTicks(vote.VoteTicks))) < cutoff)
            .Select(pair => pair.Key)
            .ToArray();
        foreach (string key in remove)
        {
            rows.Remove(key);
        }

        if (remove.Length != 0)
        {
            version++;
            tableEtag = NextEtag();
        }

        return (Success(request, 0), [], []);
    }

    private (FogMembershipReply Reply, IReadOnlyList<FogMembershipRow> Entries, IReadOnlyList<FogMembershipVote> Votes) DeleteAll(FogMembershipRequest request)
    {
        rows.Clear();
        version++;
        tableEtag = NextEtag();
        return (Success(request, 0), [], []);
    }

    private FogMembershipReply Success(FogMembershipRequest request, int count) =>
        new(request.Op, boot, true, null, version, tableEtag, count);

    private FogMembershipReply Failure(FogMembershipRequest request, string error) =>
        new(request.Op, boot, false, error, version, tableEtag, 0);

    private string NextEtag() => boot + "-" + (++sequence).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private sealed record RowState(FogMembershipRow Row, List<FogMembershipVote> Votes);
}
