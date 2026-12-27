using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Membership;

namespace NinePSharp.Fog.Silo;

/// <summary>
/// The silo's two ways to the data node: the membership table's and the grains'. Each is an
/// environment of its own on the machine's mount, taking its system calls one at a time, so that
/// a slow save of a grain does not hold up the table a silo is judged alive by.
/// </summary>
internal sealed class FogDataNode : IAsyncDisposable
{
    private readonly Process table;
    private readonly Process grains;

    internal FogDataNode(Process machine, string directory)
    {
        table = machine.ForkEnvironment(RforkFlags.Cfdg);
        grains = machine.ForkEnvironment(RforkFlags.Cfdg);
        Table = new FogMembershipMountSlots(table, directory);
        Grains = new FogMembershipMountSlots(grains, directory + "/grains");
    }

    internal FogMembershipMountSlots Table { get; }

    internal FogMembershipMountSlots Grains { get; }

    public async ValueTask DisposeAsync()
    {
        await grains.EndEnvironmentAsync();
        await table.EndEnvironmentAsync();
    }
}
