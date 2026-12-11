using NinePSharp.Fog.Server;
using Orleans;
using Orleans.Messaging;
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

    public Task InitializeMembershipTable(bool tryInitTableVersion) => throw new NotImplementedException();

    public Task DeleteMembershipTableEntries(string clusterId) => throw new NotImplementedException();

    public Task CleanupDefunctSiloEntries(DateTimeOffset beforeDate) => throw new NotImplementedException();

    public Task<MembershipTableData> ReadRow(SiloAddress key) => throw new NotImplementedException();

    public Task<MembershipTableData> ReadAll() => throw new NotImplementedException();

    public Task<bool> InsertRow(MembershipEntry entry, TableVersion tableVersion) => throw new NotImplementedException();

    public Task<bool> UpdateRow(MembershipEntry entry, string etag, TableVersion tableVersion) => throw new NotImplementedException();

    public Task UpdateIAmAlive(MembershipEntry entry) => throw new NotImplementedException();
}
