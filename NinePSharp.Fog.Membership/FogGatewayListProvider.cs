using Orleans;
using Orleans.Messaging;
using Orleans.Runtime;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// Publishes the admitted <c>Active</c> rows with a nonzero proxy port as Orleans gateway URIs.
/// The provider is updatable and expires at the configured worker poll interval.
/// </summary>
public sealed class FogGatewayListProvider : IGatewayListProvider
{
    private readonly IMembershipTable table;
    private readonly FogMembershipOptions options;

    public FogGatewayListProvider(IMembershipTable table, FogMembershipOptions options)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(options);
        this.table = table;
        this.options = options;
    }

    public TimeSpan MaxStaleness => options.MaxStaleness;

    public bool IsUpdatable => true;

    public Task InitializeGatewayListProvider() => table.InitializeMembershipTable(false);

    public async Task<IList<Uri>> GetGateways()
    {
        MembershipTableData snapshot = await table.ReadAll().ConfigureAwait(false);
        var gateways = new List<Uri>();
        foreach (var member in snapshot.Members)
        {
            MembershipEntry entry = member.Item1;
            if (entry.Status == SiloStatus.Active && entry.ProxyPort != 0)
            {
                SiloAddress address = SiloAddress.New(
                    entry.SiloAddress.Endpoint.Address,
                    entry.ProxyPort,
                    entry.SiloAddress.Generation);
                gateways.Add(Utils.ToGatewayUri(address));
            }
        }

        return gateways;
    }
}
