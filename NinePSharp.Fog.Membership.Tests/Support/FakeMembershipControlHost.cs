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
internal sealed class FakeMembershipControlHost : IMembershipTableHost
{
    internal const string ServiceId = "fog-test";
    internal const string ClusterId = "cluster-test";
    internal const int MaximumBytes = 65536;
    internal const int MaximumRows = 4096;

    private readonly FogMembershipLedger ledger = new(ServiceId, ClusterId);
    private readonly X509Certificate2 serverCertificate;
    private readonly X509Certificate2 nodeCertificate;
    private readonly FogNodePolicy policy;
    private readonly FogNinePDispatcher dispatcher;
    private readonly FogNodeListener listener;

    internal FakeMembershipControlHost()
    {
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

    public int Version => ledger.Version;

    public string TableEtag => ledger.TableEtag;

    public int Count => ledger.Count;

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

    public IFogMembershipExecutor Executor(FogMembershipOptions options) => new FogMembershipControlExecutor(Client, options);

    public async ValueTask DisposeAsync()
    {
        await listener.DisposeAsync();
        await dispatcher.CloseSessionAsync("s");
        serverCertificate.Dispose();
        nodeCertificate.Dispose();
    }

    /// <summary>Inserts a row without going through admission, for read/cleanup/gateway fixtures.</summary>
    public void Seed(FogMembershipRow row, params FogMembershipVote[] votes) => ledger.Seed(row, votes);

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
        if (request.Op == FogMembershipOp.Init)
        {
            LastTryInit = request.TryInit;
        }

        FogMembershipResult result = ledger.Apply(request, entry, suspects);
        return (result.Reply, result.Entries, result.Votes);
    }
}
