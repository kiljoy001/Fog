using NinePSharp.Fog;
using NinePSharp.Fog.Membership.Tests.Support;
using Orleans;
using Orleans.Runtime;
using Reqnroll;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests.Features;

[Binding]
public sealed class MembershipSteps
{
    private readonly Dictionary<string, SiloAddress> silos = new(StringComparer.Ordinal);
    private MembershipTableFixture fixture = null!;
    private FogException? refusal;
    private TableVersion beforeVersion = null!;
    private string beforeRowEtag = string.Empty;
    private DateTime heartbeat;
    private IList<Uri> gateways = null!;

    [Given("a control host with an admitted silo {string} at {string}")]
    public void AdmittedSilo(string name, string endpoint)
    {
        fixture = new MembershipTableFixture();
        SiloAddress address = Address(endpoint);
        silos.Add(name, address);
        fixture.Admissions.Admit(address, "did:" + name);
    }

    [Given("the membership table is initialized")]
    public async Task Initialize() => await fixture.InitializeAsync();

    [Given("an unadmitted silo {string} at {string}")]
    public void UnadmittedSilo(string name, string endpoint)
    {
        SiloAddress address = Address(endpoint);
        silos.Add(name, address);
        fixture.Admissions.Enroll(address, "did:" + name);
    }

    [Given("silo {string} has joined")]
    public async Task Joined(string name)
    {
        await fixture.InsertAsync(MembershipTestData.Entry(silos[name], start: MembershipTestData.Start, alive: MembershipTestData.Start));
    }

    [Given("silo {string} is {string} since 10 days ago")]
    public async Task DeadSince(string name, string status)
    {
        await fixture.InsertAsync(MembershipTestData.Entry(
            silos[name],
            Enum.Parse<SiloStatus>(status),
            start: MembershipTestData.Start.AddDays(-10),
            alive: MembershipTestData.Start.AddDays(-10)));
    }

    [Given("an active silo {string} joined 10 days ago")]
    public async Task ActiveLongAgo(string name)
    {
        var address = MembershipTestData.Address(11112 + silos.Count);
        silos.Add(name, address);
        fixture.Admissions.Admit(address, "did:" + name);
        await fixture.InsertAsync(MembershipTestData.Entry(
            address,
            SiloStatus.Active,
            start: MembershipTestData.Start.AddDays(-10),
            alive: MembershipTestData.Start.AddDays(-10)));
    }

    [Given("silo {string} is active with proxy port {int}")]
    public async Task ActiveWithProxy(string name, int port)
    {
        fixture.Admissions.Admit(silos[name], "did:" + name);
        await fixture.InsertAsync(MembershipTestData.Entry(silos[name], SiloStatus.Active, port));
    }

    [Given("silo {string} is admitted and created with proxy port {int}")]
    public async Task CreatedWithProxy(string name, int port)
    {
        var address = MembershipTestData.Address(11113 + silos.Count);
        silos.Add(name, address);
        fixture.Admissions.Admit(address, "did:" + name);
        await fixture.InsertAsync(MembershipTestData.Entry(address, SiloStatus.Created, port));
    }

    [Given("an unadmitted silo {string} is active with proxy port {int}")]
    public void UnadmittedActive(string name, int port)
    {
        var address = MembershipTestData.Address(11114 + silos.Count);
        silos.Add(name, address);
        fixture.Admissions.Enroll(address, "did:" + name);
        fixture.Host.Seed(MembershipTestData.Row(address, FogMemberStatus.Active, port));
    }

    [When("silo {string} joins with status {string}")]
    public async Task Join(string name, string status)
    {
        try
        {
            await fixture.InsertAsync(MembershipTestData.Entry(silos[name], Enum.Parse<SiloStatus>(status)));
        }
        catch (FogException error)
        {
            refusal = error;
        }
    }

    [When("silo {string} sends a heartbeat")]
    public async Task Heartbeat(string name)
    {
        var address = silos[name];
        beforeVersion = await fixture.VersionAsync();
        beforeRowEtag = Assert.Single((await fixture.Table.ReadRow(address)).Members).Item2;
        heartbeat = MembershipTestData.Alive;
        await fixture.Table.UpdateIAmAlive(MembershipTestData.Entry(address, alive: heartbeat));
    }

    [When("cleanup runs before 5 days ago")]
    public async Task Cleanup() =>
        await fixture.Table.CleanupDefunctSiloEntries(new DateTimeOffset(MembershipTestData.Start.AddDays(-5)));

    [When("the table is deleted for its cluster")]
    public async Task DeleteAll() =>
        await fixture.Table.DeleteMembershipTableEntries(FakeMembershipControlHost.ClusterId);

    [When("the gateway list is read")]
    public async Task ReadGateways()
    {
        await fixture.Gateway.InitializeGatewayListProvider();
        gateways = await fixture.Gateway.GetGateways();
    }

    [Then("reading silo {string} returns its entry with a row etag")]
    public async Task ReadJoined(string name)
    {
        var snapshot = await fixture.Table.ReadRow(silos[name]);
        var member = Assert.Single(snapshot.Members);
        Assert.Equal(silos[name], member.Item1.SiloAddress);
        Assert.False(string.IsNullOrEmpty(member.Item2));
    }

    [Then("reading silo {string} returns no entry and version 0")]
    public async Task ReadAbsent(string name)
    {
        var snapshot = await fixture.Table.ReadRow(silos[name]);
        Assert.Empty(snapshot.Members);
        Assert.Equal(0, snapshot.Version.Version);
    }

    [Then("the join is refused as unadmitted")]
    public void Refused() => Assert.Equal("denied", refusal?.Code);

    [Then("the table version and row etag are unchanged")]
    public async Task VersionAndRowEtagUnchanged()
    {
        var snapshot = await fixture.Table.ReadRow(silos["one"]);
        Assert.Equal(beforeVersion, snapshot.Version);
        Assert.Equal(beforeRowEtag, Assert.Single(snapshot.Members).Item2);
    }

    [Then("the alive time is the heartbeat time")]
    public async Task AliveTime()
    {
        var member = Assert.Single((await fixture.Table.ReadRow(silos["one"])).Members).Item1;
        Assert.Equal(heartbeat, member.IAmAliveTime);
    }

    [Then("only silo {string} is removed")]
    public async Task OnlyRemoved(string name)
    {
        var snapshot = await fixture.Table.ReadAll();
        Assert.DoesNotContain(snapshot.Members, member => member.Item1.SiloAddress == silos[name]);
        Assert.Single(snapshot.Members);
    }

    [Then("the table has no rows")]
    public async Task NoRows() => Assert.Empty((await fixture.Table.ReadAll()).Members);

    [Then("silo {string} is still admitted")]
    public void StillAdmitted(string name) => Assert.True(fixture.Admissions.IsAdmitted("did:" + name));

    [Then("only silo {string} is a gateway")]
    public void OnlyGateway(string name)
    {
        var gateway = Assert.Single(gateways);
        Assert.Equal($"gwy.tcp://{silos[name].Endpoint.Address}:6000/{silos[name].Generation}", gateway.ToString());
    }

    [AfterScenario]
    public async Task DisposeScenario()
    {
        if (fixture is not null)
        {
            await fixture.DisposeAsync();
        }
    }

    private static SiloAddress Address(string endpoint)
    {
        string[] parts = endpoint.Split(':');
        return MembershipTestData.Address(parts[0], int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture));
    }
}
