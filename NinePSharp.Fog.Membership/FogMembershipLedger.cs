using System.Globalization;
using System.Security.Cryptography;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// The <c>fogmember-v1</c> table and its eight operations, as the control host applies them: an
/// insert or update succeeds only against the current table version and etag (and an update only
/// against the row's etag), each success moves the table to a new version and etag, alive times
/// only ever move forward without changing the version, and cleanup drops only dead rows whose
/// last sign of life is older than the cut. The ledger holds no lock of its own beyond its state;
/// callers that persist it take <see cref="Snapshot"/> after a change and <see cref="Restore"/> to
/// undo one that could not be kept.
/// </summary>
public sealed class FogMembershipLedger
{
    private readonly object gate = new();
    private readonly string serviceId;
    private readonly string clusterId;
    private readonly Dictionary<string, Row> rows = new(StringComparer.Ordinal);
    private string boot;
    private int version;
    private long sequence;
    private string tableEtag;

    /// <summary>A new, empty table with a fresh boot identity.</summary>
    public FogMembershipLedger(string serviceId, string clusterId)
        : this(serviceId, clusterId, FreshBoot())
    {
    }

    private FogMembershipLedger(string serviceId, string clusterId, string boot)
    {
        ArgumentException.ThrowIfNullOrEmpty(serviceId);
        ArgumentException.ThrowIfNullOrEmpty(clusterId);
        if (serviceId.Any(char.IsWhiteSpace) || clusterId.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException("A table's service and cluster are plain names.");
        }

        this.serviceId = serviceId;
        this.clusterId = clusterId;
        this.boot = boot;
        tableEtag = NextEtag();
    }

    /// <summary>The table's boot identity, which every request after Init must name.</summary>
    public string Boot
    {
        get
        {
            lock (gate)
            {
                return boot;
            }
        }
    }

    /// <summary>The table's current version.</summary>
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

    /// <summary>The table's current etag.</summary>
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

    /// <summary>The number of rows in the table.</summary>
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

    /// <summary>A ledger holding a persisted table: whose it is, its boot, version, etags and rows survive.</summary>
    public static FogMembershipLedger FromSnapshot(FogMembershipSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var ledger = new FogMembershipLedger(snapshot.ServiceId, snapshot.ClusterId, snapshot.Boot);
        ledger.Load(snapshot);
        return ledger;
    }

    /// <summary>Applies one request and returns its reply, the rows and the votes it reads.</summary>
    public FogMembershipResult Apply(
        FogMembershipRequest request,
        IReadOnlyList<FogMembershipRow> entry,
        IReadOnlyList<FogMembershipVote> suspects)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(suspects);
        lock (gate)
        {
            if (!string.Equals(request.ServiceId, serviceId, StringComparison.Ordinal) ||
                !string.Equals(request.ClusterId, clusterId, StringComparison.Ordinal))
            {
                return Failure(request, "cluster");
            }

            if (request.Op == FogMembershipOp.Init)
            {
                return new FogMembershipResult(new FogMembershipReply(request.Op, boot, true, null, version, tableEtag, 0), [], [], false);
            }

            if (!string.Equals(request.ControlBoot, boot, StringComparison.Ordinal))
            {
                return Failure(request, "boot");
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
                _ => Failure(request, "invalid"),
            };
        }
    }

    /// <summary>Inserts a row without a request, for fixtures and imports; the row etag is assigned.</summary>
    public void Seed(FogMembershipRow row, params FogMembershipVote[] votes)
    {
        ArgumentNullException.ThrowIfNull(row);
        lock (gate)
        {
            FogMembershipRow stored = row with { RowEtag = NextEtag() };
            rows.Add(Key(stored.Ip, stored.Port, stored.Generation), new Row(stored, [.. votes]));
        }
    }

    /// <summary>The whole table as it stands, to persist or to restore later.</summary>
    public FogMembershipSnapshot Snapshot()
    {
        lock (gate)
        {
            return new FogMembershipSnapshot(
                serviceId,
                clusterId,
                boot,
                version,
                tableEtag,
                sequence,
                [.. rows.Values.Select(row => row.Value).OrderBy(row => Key(row.Ip, row.Port, row.Generation), StringComparer.Ordinal)],
                [.. rows.Values.SelectMany(row => row.Votes).OrderBy(VoteOrder, StringComparer.Ordinal)]);
        }
    }

    /// <summary>Puts the table back as a snapshot of this same table holds it.</summary>
    public void Restore(FogMembershipSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(snapshot.ServiceId, serviceId, StringComparison.Ordinal) ||
            !string.Equals(snapshot.ClusterId, clusterId, StringComparison.Ordinal))
        {
            throw new FogException("cluster");
        }

        lock (gate)
        {
            Load(snapshot);
        }
    }

    private static string FreshBoot() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    private static string Key(string ip, int port, int generation) =>
        ip + ":" + port.ToString(CultureInfo.InvariantCulture) + ":" + generation.ToString(CultureInfo.InvariantCulture);

    private static string VoteOrder(FogMembershipVote vote) =>
        Key(vote.TargetIp, vote.TargetPort, vote.TargetGeneration) + "#" + vote.Ordinal.ToString("D10", CultureInfo.InvariantCulture);

    private static bool Address(FogMembershipRequest request, out string key)
    {
        // Stryker disable once String : a request without a whole address is refused before its key is read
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

    private static long LastSign(Row row) =>
        Math.Max(
            Math.Max(FogMembershipTime.ParseTicks(row.Value.StartTicks), FogMembershipTime.ParseTicks(row.Value.AliveTicks)),
            row.Votes.Count == 0 ? 0 : row.Votes.Max(vote => FogMembershipTime.ParseTicks(vote.VoteTicks)));

    private void Load(FogMembershipSnapshot snapshot)
    {
        var loaded = new Dictionary<string, Row>(StringComparer.Ordinal);
        foreach (FogMembershipRow row in snapshot.Rows)
        {
            string key = Key(row.Ip, row.Port, row.Generation);
            if (row.RowEtag is null || !loaded.TryAdd(key, new Row(row, [])))
            {
                throw new FogException("invalid-request");
            }
        }

        foreach (FogMembershipVote vote in snapshot.Votes)
        {
            if (!loaded.TryGetValue(Key(vote.TargetIp, vote.TargetPort, vote.TargetGeneration), out Row? target))
            {
                throw new FogException("invalid-request");
            }

            target.Votes.Add(vote);
        }

        if (snapshot.Version < 0 || snapshot.Sequence < 0 || string.IsNullOrEmpty(snapshot.TableEtag))
        {
            throw new FogException("invalid-request");
        }

        boot = snapshot.Boot;
        version = snapshot.Version;
        tableEtag = snapshot.TableEtag;
        sequence = snapshot.Sequence;
        rows.Clear();
        foreach ((string key, Row row) in loaded)
        {
            rows.Add(key, row);
        }
    }

    private FogMembershipResult ReadRow(FogMembershipRequest request)
    {
        if (!Address(request, out string key))
        {
            return Failure(request, "invalid");
        }

        if (!rows.TryGetValue(key, out Row? row))
        {
            return Success(request, 0, [], [], false);
        }

        return Success(request, 1, [row.Value], [.. row.Votes], false);
    }

    private FogMembershipResult ReadAll(FogMembershipRequest request) =>
        Success(
            request,
            rows.Count,
            [.. rows.Values.Select(row => row.Value)],
            [.. rows.Values.SelectMany(row => row.Votes)
                .OrderBy(vote => vote.TargetIp, StringComparer.Ordinal)
                .ThenBy(vote => vote.TargetPort)
                .ThenBy(vote => vote.TargetGeneration)
                .ThenBy(vote => vote.Ordinal)],
            false);

    private FogMembershipResult Insert(FogMembershipRequest request, IReadOnlyList<FogMembershipRow> entry, IReadOnlyList<FogMembershipVote> suspects)
    {
        if (!Address(request, out string key) || entry.Count != 1 || !Matches(request, entry[0]))
        {
            return Failure(request, "invalid");
        }

        if (request.TableVersion != version + 1 || !string.Equals(request.TableEtag, tableEtag, StringComparison.Ordinal) || rows.ContainsKey(key))
        {
            return Failure(request, "conflict");
        }

        rows.Add(key, new Row(entry[0] with { RowEtag = NextEtag() }, [.. suspects]));
        version++;
        tableEtag = NextEtag();
        return Success(request, 0, [], [], true);
    }

    private FogMembershipResult Update(FogMembershipRequest request, IReadOnlyList<FogMembershipRow> entry, IReadOnlyList<FogMembershipVote> suspects)
    {
        if (!Address(request, out string key) || entry.Count != 1 || !Matches(request, entry[0]))
        {
            return Failure(request, "invalid");
        }

        if (!rows.TryGetValue(key, out Row? current) ||
            !string.Equals(request.RowEtag, current.Value.RowEtag, StringComparison.Ordinal) ||
            request.TableVersion != version + 1 ||
            !string.Equals(request.TableEtag, tableEtag, StringComparison.Ordinal))
        {
            return Failure(request, "conflict");
        }

        rows[key] = new Row(entry[0] with { RowEtag = NextEtag() }, [.. suspects]);
        version++;
        tableEtag = NextEtag();
        return Success(request, 0, [], [], true);
    }

    private FogMembershipResult Alive(FogMembershipRequest request, IReadOnlyList<FogMembershipRow> entry)
    {
        if (!Address(request, out string key) || entry.Count != 1 || !Matches(request, entry[0]))
        {
            return Failure(request, "invalid");
        }

        bool changed = false;
        if (rows.TryGetValue(key, out Row? current))
        {
            long had = FogMembershipTime.ParseTicks(current.Value.AliveTicks);
            long alive = Math.Max(had, FogMembershipTime.ParseTicks(entry[0].AliveTicks));
            if (alive != had)
            {
                rows[key] = current with { Value = current.Value with { AliveTicks = FogMembershipTime.FormatTicks(alive) } };
                changed = true;
            }
        }

        return Success(request, 0, [], [], changed);
    }

    private FogMembershipResult Cleanup(FogMembershipRequest request)
    {
        if (request.BeforeTicks is null)
        {
            return Failure(request, "invalid");
        }

        long cutoff = FogMembershipTime.ParseTicks(request.BeforeTicks);
        string[] remove = [.. rows
            .Where(pair => pair.Value.Value.Status == FogMemberStatus.Dead && LastSign(pair.Value) < cutoff)
            .Select(pair => pair.Key)];
        foreach (string key in remove)
        {
            rows.Remove(key);
        }

        if (remove.Length != 0)
        {
            version++;
            tableEtag = NextEtag();
        }

        return Success(request, 0, [], [], remove.Length != 0);
    }

    private FogMembershipResult DeleteAll(FogMembershipRequest request)
    {
        rows.Clear();
        version++;
        tableEtag = NextEtag();
        return Success(request, 0, [], [], true);
    }

    private FogMembershipResult Success(
        FogMembershipRequest request,
        int count,
        IReadOnlyList<FogMembershipRow> entries,
        IReadOnlyList<FogMembershipVote> votes,
        bool changed) =>
        new(new FogMembershipReply(request.Op, boot, true, null, version, tableEtag, count), entries, votes, changed);

    private FogMembershipResult Failure(FogMembershipRequest request, string error) =>
        new(new FogMembershipReply(request.Op, boot, false, error, version, tableEtag, 0), [], [], false);

    private string NextEtag() => boot + "-" + (++sequence).ToString(CultureInfo.InvariantCulture);

    private sealed record Row(FogMembershipRow Value, List<FogMembershipVote> Votes);
}
