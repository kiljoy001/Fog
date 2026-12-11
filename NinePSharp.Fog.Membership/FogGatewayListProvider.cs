using Orleans.Messaging;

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

    public TimeSpan MaxStaleness => throw new NotImplementedException();

    public bool IsUpdatable => throw new NotImplementedException();

    public Task InitializeGatewayListProvider() => throw new NotImplementedException();

    public Task<IList<Uri>> GetGateways() => throw new NotImplementedException();
}
