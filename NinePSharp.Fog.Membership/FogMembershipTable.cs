using System.Net;
using NinePSharp.Fog.Server;
using Orleans;
using Orleans.Runtime;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// Maps the pinned Orleans 10.3.1 membership contract onto the control host's bounded
/// <c>fogmember-v1</c> transactions. Every operation is one atomic 9P transaction; only an actual
/// table conflict maps to false, while transport and protocol failures throw.
/// </summary>
public sealed class FogMembershipTable : IMembershipTable
{
    private readonly FogTransactionClient client;
    private readonly IAdmissionList admissions;
    private readonly FogMembershipOptions options;
    private string? controlBoot;

    public FogMembershipTable(FogTransactionClient client, IAdmissionList admissions, FogMembershipOptions options)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(admissions);
        ArgumentNullException.ThrowIfNull(options);
        this.client = client;
        this.admissions = admissions;
        this.options = options;
    }

    public async Task InitializeMembershipTable(bool tryInitTableVersion)
    {
        Result result = await ExecuteAsync(Request(FogMembershipOp.Init, tryInit: tryInitTableVersion, includeBoot: false)).ConfigureAwait(false);
        if (!result.Reply.Ok)
        {
            throw Failure(result.Reply);
        }

        controlBoot = result.Reply.ControlBoot;
    }

    public async Task DeleteMembershipTableEntries(string clusterId)
    {
        if (!string.Equals(clusterId, options.ClusterId, StringComparison.Ordinal))
        {
            throw new FogException("cluster");
        }

        Result result = await ExecuteAsync(Request(FogMembershipOp.DeleteAll)).ConfigureAwait(false);
        if (!result.Reply.Ok)
        {
            throw Failure(result.Reply);
        }
    }

    public async Task CleanupDefunctSiloEntries(DateTimeOffset beforeDate)
    {
        string before = FogMembershipTime.FormatTicks(beforeDate.UtcDateTime.Ticks);
        Result result = await ExecuteAsync(Request(FogMembershipOp.Cleanup, beforeTicks: before)).ConfigureAwait(false);
        if (!result.Reply.Ok)
        {
            throw Failure(result.Reply);
        }
    }

    public async Task<MembershipTableData> ReadRow(SiloAddress key)
    {
        ArgumentNullException.ThrowIfNull(key);
        Result result = await ExecuteAsync(Request(FogMembershipOp.ReadRow, key), read: true).ConfigureAwait(false);
        if (!result.Reply.Ok)
        {
            throw Failure(result.Reply);
        }

        var version = new TableVersion(result.Reply.TableVersion, result.Reply.TableEtag);
        if (result.Entries.Count == 0)
        {
            return new MembershipTableData(version);
        }

        if (result.Entries.Count != 1)
        {
            throw new FogException("invalid-request");
        }

        FogMembershipRow row = result.Entries[0];
        return IsAdmitted(row)
            ? new MembershipTableData(Tuple.Create(ToEntry(row, result.Votes), RowEtag(row)), version)
            : new MembershipTableData(version);
    }

    public async Task<MembershipTableData> ReadAll()
    {
        Result result = await ExecuteAsync(Request(FogMembershipOp.ReadAll), read: true).ConfigureAwait(false);
        if (!result.Reply.Ok)
        {
            throw Failure(result.Reply);
        }

        var version = new TableVersion(result.Reply.TableVersion, result.Reply.TableEtag);
        var members = new List<Tuple<MembershipEntry, string>>();
        foreach (FogMembershipRow row in result.Entries)
        {
            if (IsAdmitted(row))
            {
                members.Add(Tuple.Create(ToEntry(row, result.Votes), RowEtag(row)));
            }
        }

        return new MembershipTableData(members, version);
    }

    public async Task<bool> InsertRow(MembershipEntry entry, TableVersion tableVersion)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(tableVersion);
        if (!TryAdmit(entry.SiloAddress))
        {
            throw new FogException("denied");
        }

        Result result = await ExecuteAsync(
            Request(
                FogMembershipOp.Insert,
                entry.SiloAddress,
                tableVersion: tableVersion.Version,
                tableEtag: tableVersion.VersionEtag),
            [ToRow(entry, FogMembershipOp.Insert)],
            ToVotes(entry)).ConfigureAwait(false);
        return ConflictOrTrue(result.Reply);
    }

    public async Task<bool> UpdateRow(MembershipEntry entry, string etag, TableVersion tableVersion)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(etag);
        ArgumentNullException.ThrowIfNull(tableVersion);
        Result result = await ExecuteAsync(
            Request(
                FogMembershipOp.Update,
                entry.SiloAddress,
                tableVersion: tableVersion.Version,
                tableEtag: tableVersion.VersionEtag,
                rowEtag: etag),
            [ToRow(entry, FogMembershipOp.Update)],
            ToVotes(entry)).ConfigureAwait(false);
        return ConflictOrTrue(result.Reply);
    }

    public async Task UpdateIAmAlive(MembershipEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (!TryAdmit(entry.SiloAddress))
        {
            throw new FogException("denied");
        }

        Result result = await ExecuteAsync(
            Request(FogMembershipOp.Alive, entry.SiloAddress),
            [ToRow(entry, FogMembershipOp.Alive)]).ConfigureAwait(false);
        if (!result.Reply.Ok)
        {
            throw Failure(result.Reply);
        }
    }

    internal static SiloStatus FromStatus(FogMemberStatus status) => status switch
    {
        FogMemberStatus.None => SiloStatus.None,
        FogMemberStatus.Created => SiloStatus.Created,
        FogMemberStatus.Joining => SiloStatus.Joining,
        FogMemberStatus.Active => SiloStatus.Active,
        FogMemberStatus.ShuttingDown => SiloStatus.ShuttingDown,
        FogMemberStatus.Stopping => SiloStatus.Stopping,
        FogMemberStatus.Dead => SiloStatus.Dead,
        _ => throw new FogException("invalid-request"),
    };

    private static IReadOnlyList<FogMembershipVote> ToVotes(MembershipEntry entry)
    {
        if (entry.SuspectTimes is null)
        {
            return [];
        }

        SiloAddress target = entry.SiloAddress;
        var votes = new List<FogMembershipVote>(entry.SuspectTimes.Count);
        for (int ordinal = 0; ordinal < entry.SuspectTimes.Count; ordinal++)
        {
            (SiloAddress suspector, DateTime at) = entry.SuspectTimes[ordinal];
            votes.Add(new FogMembershipVote(
                target.Endpoint.Address.ToString(),
                target.Endpoint.Port,
                target.Generation,
                ordinal,
                suspector.Endpoint.Address.ToString(),
                suspector.Endpoint.Port,
                suspector.Generation,
                FogMembershipTime.Format(at)));
        }

        return votes;
    }

    private static MembershipEntry ToEntry(FogMembershipRow row, IReadOnlyList<FogMembershipVote> votes)
    {
        var suspects = votes
            .Where(vote => string.Equals(vote.TargetIp, row.Ip, StringComparison.Ordinal) &&
                vote.TargetPort == row.Port && vote.TargetGeneration == row.Generation)
            .OrderBy(vote => vote.Ordinal)
            .Select(vote => Tuple.Create(
                SiloAddress.New(IPAddress.Parse(vote.SuspectorIp), vote.SuspectorPort, vote.SuspectorGeneration),
                FogMembershipTime.Parse(vote.VoteTicks)))
            .ToList();
        return new MembershipEntry
        {
            SiloAddress = Address(row),
            Status = FromStatus(row.Status),
            ProxyPort = row.ProxyPort,
            HostName = row.HostName!,
            SiloName = row.SiloName!,
            RoleName = row.RoleName!,
            UpdateZone = row.UpdateZone,
            FaultZone = row.FaultZone,
            StartTime = FogMembershipTime.Parse(row.StartTicks),
            IAmAliveTime = FogMembershipTime.Parse(row.AliveTicks),
            SuspectTimes = suspects,
        };
    }

    private static SiloAddress Address(FogMembershipRow row) =>
        SiloAddress.New(IPAddress.Parse(row.Ip), row.Port, row.Generation);

    private static string RowEtag(FogMembershipRow row) => row.RowEtag ?? throw new FogException("invalid-request");

    private static FogMemberStatus ToStatus(SiloStatus status) => status switch
    {
        SiloStatus.None => FogMemberStatus.None,
        SiloStatus.Created => FogMemberStatus.Created,
        SiloStatus.Joining => FogMemberStatus.Joining,
        SiloStatus.Active => FogMemberStatus.Active,
        SiloStatus.ShuttingDown => FogMemberStatus.ShuttingDown,
        SiloStatus.Stopping => FogMemberStatus.Stopping,
        SiloStatus.Dead => FogMemberStatus.Dead,
        _ => throw new FogException("invalid-request"),
    };

    private static bool ConflictOrTrue(FogMembershipReply reply)
    {
        if (reply.Ok)
        {
            return true;
        }

        if (reply.Error is "conflict")
        {
            return false;
        }

        throw Failure(reply);
    }

    private static FogException Failure(FogMembershipReply reply) => new(reply.Error ?? "unavailable");

    private async Task<Result> ExecuteAsync(
        FogMembershipRequest request,
        IReadOnlyList<FogMembershipRow>? entry = null,
        IReadOnlyList<FogMembershipVote>? votes = null,
        bool read = false,
        CancellationToken cancellationToken = default)
    {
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
        IReadOnlyList<FogMembershipVote> suspectVotes = read
            ? FogMembershipCodec.ParseVotes(result["suspects"], options.MaximumBytes, options.MaximumRows)
            : [];
        if (reply.Op != request.Op || (read && reply.RowCount != entries.Count))
        {
            throw new FogException("invalid-request");
        }

        return new Result(reply, entries, suspectVotes);
    }

    private FogMembershipRequest Request(
        FogMembershipOp op,
        SiloAddress? address = null,
        bool tryInit = false,
        int? tableVersion = null,
        string? tableEtag = null,
        string? rowEtag = null,
        string? beforeTicks = null,
        bool includeBoot = true)
    {
        return new FogMembershipRequest(
            op,
            options.ServiceId,
            options.ClusterId,
            includeBoot ? RequireBoot() : null,
            tryInit,
            address?.Endpoint.Address.ToString(),
            address?.Endpoint.Port,
            address?.Generation,
            tableVersion,
            tableEtag,
            rowEtag,
            beforeTicks);
    }

    private FogMembershipRow ToRow(MembershipEntry entry, FogMembershipOp op)
    {
        SiloAddress address = entry.SiloAddress;
        string? node = admissions.Node(address);
        string? boot = admissions.NodeBoot(address);
        if (node is null || boot is null)
        {
            if (op != FogMembershipOp.Update)
            {
                throw new FogException("denied");
            }

            node = "node";
            boot = new string('0', 64);
        }

        return new FogMembershipRow(
            node,
            boot,
            address.Endpoint.Address.ToString(),
            address.Endpoint.Port,
            address.Generation,
            ToStatus(entry.Status),
            entry.ProxyPort,
            entry.HostName,
            entry.SiloName,
            entry.RoleName,
            entry.UpdateZone,
            entry.FaultZone,
            FogMembershipTime.Format(entry.StartTime),
            FogMembershipTime.Format(entry.IAmAliveTime),
            null);
    }

    private bool TryAdmit(SiloAddress address)
    {
        string? did = admissions.Resolve(address);
        return did is not null && admissions.IsAdmitted(did);
    }

    private bool IsAdmitted(FogMembershipRow row)
    {
        SiloAddress address = Address(row);
        string? did = admissions.Resolve(address);
        return did is not null && admissions.IsAdmitted(did);
    }

    private string RequireBoot() => controlBoot ?? throw new FogException("not-ready");

    private readonly record struct Result(
        FogMembershipReply Reply,
        IReadOnlyList<FogMembershipRow> Entries,
        IReadOnlyList<FogMembershipVote> Votes);
}
