using System.Net;
using Microsoft.Extensions.Hosting;
using Orleans.Hosting;
using Orleans.Runtime;
using Xunit;

namespace NinePSharp.Fog.Membership.Tests;

public sealed class ConfiguredAdmissionListTests
{
    private static readonly string Boot = new('a', 64);

    [Fact]
    public void AListedEndpointIsItsNodeWhateverItsGeneration()
    {
        var list = new FogConfiguredAdmissionList([new FogAdmittedSilo(new IPEndPoint(IPAddress.Loopback, 11111), "edwards", Boot)]);
        foreach (int generation in new[] { 1, 2, 99 })
        {
            SiloAddress address = SiloAddress.New(IPAddress.Loopback, 11111, generation);
            Assert.Equal("fog:edwards", list.Resolve(address));
            Assert.Equal("edwards", list.Node(address));
            Assert.Equal(Boot, list.NodeBoot(address));
        }

        Assert.True(list.IsAdmitted("fog:edwards"));
    }

    [Fact]
    public void AnEndpointNotListedIsNoOne()
    {
        var list = new FogConfiguredAdmissionList([new FogAdmittedSilo(new IPEndPoint(IPAddress.Loopback, 11111), "edwards", Boot)]);
        SiloAddress other = SiloAddress.New(IPAddress.Loopback, 11112, 1);
        SiloAddress elsewhere = SiloAddress.New(IPAddress.Parse("10.0.0.1"), 11111, 1);
        Assert.Null(list.Resolve(other));
        Assert.Null(list.Node(other));
        Assert.Null(list.NodeBoot(other));
        Assert.Null(list.Resolve(elsewhere));
        Assert.False(list.IsAdmitted("fog:pop-os"));
        Assert.False(list.IsAdmitted("edwards"));
        Assert.False(list.IsAdmitted("did:edwards"));
        Assert.False(list.IsAdmitted("fog:"));
        Assert.False(list.IsAdmitted(null!));
        Assert.Throws<ArgumentNullException>(() => list.Resolve(null!));
    }

    [Theory]
    [InlineData("", "a")]
    [InlineData("two words", "a")]
    [InlineData("node", "A")]
    [InlineData("node", "g")]
    [InlineData("node", "short")]
    [InlineData("node", null)]
    public void AnEntryMustNameItsNodePlainlyAndItsBootInFull(string node, string? boot)
    {
        string full = boot is { Length: 1 } ? new string(boot[0], 64) : boot!;
        Assert.Throws<ArgumentException>(() => new FogConfiguredAdmissionList([new FogAdmittedSilo(new IPEndPoint(IPAddress.Loopback, 1), node, full)]));
    }

    [Fact]
    public void AnEndpointIsListedOnce()
    {
        var endpoint = new IPEndPoint(IPAddress.Loopback, 1);
        Assert.Throws<ArgumentException>(() => new FogConfiguredAdmissionList([new(endpoint, "a", Boot), new(endpoint, "b", Boot)]));
        Assert.Throws<ArgumentException>(() => new FogConfiguredAdmissionList([new FogAdmittedSilo(endpoint, new string('n', 65), Boot)]));
        Assert.NotNull(new FogConfiguredAdmissionList([new FogAdmittedSilo(endpoint, new string('n', 64), Boot)]));
        Assert.Throws<ArgumentNullException>(() => new FogConfiguredAdmissionList(null!));
        Assert.Throws<ArgumentNullException>(() => new FogConfiguredAdmissionList([null!]));
        Assert.Throws<ArgumentNullException>(() => new FogConfiguredAdmissionList([new FogAdmittedSilo(null!, "a", Boot)]));
    }

    [Fact]
    public void TheClusteringExtensionsRefuseWhatTheyNeed()
    {
        var options = new FogMembershipOptions("s", "c", TimeSpan.FromSeconds(1));
        var list = new FogConfiguredAdmissionList([]);
        Func<IServiceProvider, IFogMembershipExecutor> executor = _ => throw new InvalidOperationException();
        Assert.Throws<ArgumentNullException>(() => FogClusteringExtensions.UseFogClustering((Orleans.Hosting.ISiloBuilder)null!, options, list, executor));
        Assert.Throws<ArgumentNullException>(() => FogClusteringExtensions.UseFogClustering((Orleans.Hosting.IClientBuilder)null!, options, list, executor));
    }

    [Fact]
    public void TheClusteringExtensionsRefuseWhatTheyNeedOnARealBuilder()
    {
        var options = new FogMembershipOptions("s", "c", TimeSpan.FromSeconds(1));
        var list = new FogConfiguredAdmissionList([]);
        Func<IServiceProvider, IFogMembershipExecutor> executor = _ => throw new InvalidOperationException();
        int checks = 0;
        void Refuses(Action<FogMembershipOptions, IAdmissionList, Func<IServiceProvider, IFogMembershipExecutor>> use)
        {
            Assert.Throws<ArgumentNullException>(() => use(null!, list, executor));
            Assert.Throws<ArgumentNullException>(() => use(options, null!, executor));
            Assert.Throws<ArgumentNullException>(() => use(options, list, null!));
            checks++;
        }

        using (new Microsoft.Extensions.Hosting.HostBuilder()
            .UseOrleans(silo => Refuses((o, a, e) => silo.UseFogClustering(o, a, e)))
            .Build())
        {
        }

        using (new Microsoft.Extensions.Hosting.HostBuilder()
            .UseOrleansClient(client => Refuses((o, a, e) => client.UseFogClustering(o, a, e)))
            .Build())
        {
        }

        Assert.Equal(2, checks);
    }

    [Fact]
    public void AnEntrySaysWhatItNeeds()
    {
        ArgumentException refused = Assert.Throws<ArgumentException>(() => new FogConfiguredAdmissionList([new FogAdmittedSilo(new IPEndPoint(IPAddress.Loopback, 1), "two words", Boot)]));
        Assert.StartsWith("Each admitted silo needs an endpoint of its own, a plain node name and a 64-hex boot.", refused.Message, StringComparison.Ordinal);
        Assert.Equal("admitted", refused.ParamName);
    }

    [Fact]
    public void EndpointsWhoseAddressAndPortRunTogetherAreStillTwo()
    {
        var list = new FogConfiguredAdmissionList(
        [
            new FogAdmittedSilo(new IPEndPoint(IPAddress.Parse("10.0.0.1"), 12), "a", Boot),
            new FogAdmittedSilo(new IPEndPoint(IPAddress.Parse("10.0.0.11"), 2), "b", Boot),
        ]);
        Assert.Equal("a", list.Node(SiloAddress.New(IPAddress.Parse("10.0.0.1"), 12, 1)));
        Assert.Equal("b", list.Node(SiloAddress.New(IPAddress.Parse("10.0.0.11"), 2, 1)));
    }

    [Fact]
    public void ANodeNameMayHoldDotsUnderscoresAndDashes()
    {
        var list = new FogConfiguredAdmissionList([new FogAdmittedSilo(new IPEndPoint(IPAddress.Loopback, 1), "a.b_c-d", Boot)]);
        Assert.True(list.IsAdmitted("fog:a.b_c-d"));
        Assert.Throws<ArgumentException>(() => new FogConfiguredAdmissionList([new FogAdmittedSilo(new IPEndPoint(IPAddress.Loopback, 1), "node", "g" + new string('a', 63))]));
    }
}
