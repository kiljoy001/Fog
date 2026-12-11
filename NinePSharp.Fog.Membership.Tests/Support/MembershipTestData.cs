using System.Net;
using Orleans;
using Orleans.Runtime;

namespace NinePSharp.Fog.Membership.Tests.Support;

internal static class MembershipTestData
{
    internal static readonly DateTime Start = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    internal static readonly DateTime Alive = Start.AddMinutes(5);

    internal static SiloAddress Address(string ip, int port, int generation) =>
        SiloAddress.New(IPAddress.Parse(ip), port, generation);

    internal static SiloAddress Address(int port, int generation = 1) =>
        Address("127.0.0.1", port, generation);

    internal static MembershipEntry Entry(
        SiloAddress address,
        SiloStatus status = SiloStatus.Joining,
        int proxyPort = 0,
        string? hostName = "host",
        string? siloName = "silo",
        string? roleName = "worker",
        int updateZone = 0,
        int faultZone = 0,
        DateTime? start = null,
        DateTime? alive = null,
        List<Tuple<SiloAddress, DateTime>>? suspects = null) => new()
        {
            SiloAddress = address,
            Status = status,
            ProxyPort = proxyPort,
            HostName = hostName!,
            SiloName = siloName!,
            RoleName = roleName!,
            UpdateZone = updateZone,
            FaultZone = faultZone,
            StartTime = start ?? Start,
            IAmAliveTime = alive ?? Alive,
            SuspectTimes = suspects ?? [],
        };

    internal static FogMembershipRow Row(
        SiloAddress address,
        FogMemberStatus status = FogMemberStatus.Joining,
        int proxyPort = 0,
        string? hostName = "host",
        string? siloName = "silo",
        string? roleName = "worker",
        int updateZone = 0,
        int faultZone = 0,
        DateTime? start = null,
        DateTime? alive = null) => new(
            "silo",
            new string('a', 64),
            address.Endpoint.Address.ToString(),
            address.Endpoint.Port,
            address.Generation,
            status,
            proxyPort,
            hostName,
            siloName,
            roleName,
            updateZone,
            faultZone,
            Ticks(start ?? Start),
            Ticks(alive ?? Alive),
            null);

    internal static FogMembershipVote Vote(SiloAddress target, int ordinal, SiloAddress suspector, DateTime? at = null) => new(
        target.Endpoint.Address.ToString(),
        target.Endpoint.Port,
        target.Generation,
        ordinal,
        suspector.Endpoint.Address.ToString(),
        suspector.Endpoint.Port,
        suspector.Generation,
        Ticks(at ?? Alive));

    internal static TableVersion Next(TableVersion current) => new(current.Version + 1, current.VersionEtag);

    private static string Ticks(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture),
        DateTimeKind.Local => value.ToUniversalTime().Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => value.Ticks == 0 ? "0" : throw new ArgumentException("The fixture time must be UTC, local or zero."),
    };
}
