using NinePSharp.Constants;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

// What the namespace's walk always finds first, as 9front's does unless a create races it: srvcreate
// still refuses clone, a name in use, and a board that has gone.
public sealed class SrvDeviceTests
{
    private static readonly ResourceOperationContext Context = new(new ResourceOperationId("test", 1), 1, "glenda");

    [Fact]
    public async Task CreateRefusesCloneAndANameInUse()
    {
        SrvDevice srv = (await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync()).Kernel.Srv;
        ResourceOpenHandle lease = await srv.OpenAsync((await srv.WalkAsync(SrvDevice.Root, "clone", default))!, NinePConstants.OREAD, new(new ResourceOperationId("test", 2), 1, "glenda"), default);
        await srv.CreateAndOpenAsync(SrvDevice.Root, "posted", 0b110_110_110, NinePConstants.OWRITE, new(new ResourceOperationId("test", 3), 1, "glenda"), default);
        string board = System.Text.Encoding.UTF8.GetString((await srv.ReadAsync(lease, 0, 64, default)).Span);

        foreach (string name in new[] { "clone", "posted", board })
        {
            Assert.Equal(Errors.Exist, (await Assert.ThrowsAsync<IOException>(() => srv.CreateAndOpenAsync(SrvDevice.Root, name, 0b110_110_110, NinePConstants.OWRITE, Context, default).AsTask())).Message);
        }
    }

    [Fact]
    public async Task TheNamespaceMakesNothingInSrvButByOpeningIt()
    {
        SrvDevice srv = (await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync()).Kernel.Srv;
        await Assert.ThrowsAsync<NotSupportedException>(() => srv.CreateAsync(SrvDevice.Root, "x", false, default).AsTask());
    }

    [Fact]
    public async Task OpeningAMissingPostedPathIsShutDown()
    {
        SrvDevice srv = (await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync()).Kernel.Srv;
        var missing = new ResourceHandle(new ResourceIdentity(SrvDevice.Provider, "#s", 1ul << 2), QidType.QTFILE);

        IOException error = await Assert.ThrowsAsync<IOException>(
            () => srv.OpenAsync(missing, NinePConstants.OREAD, Context, default).AsTask());

        Assert.Equal(Errors.Shutdown, error.Message);
    }

    [Fact]
    public async Task WritingThirtyTwoBytesIsTooBig()
    {
        SrvDevice srv = (await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync()).Kernel.Srv;
        ResourceOpenHandle file = await srv.CreateAndOpenAsync(
            SrvDevice.Root, "f", 0b110_110_110, NinePConstants.OWRITE, Context, default);

        IOException error = await Assert.ThrowsAsync<IOException>(
            () => srv.WriteAsync(file, 0, new byte[32], Context, default).AsTask());

        Assert.Equal(Errors.TooBig, error.Message);
    }

    [Fact]
    public async Task AFailedSecondPostReleasesItsDescriptorLease()
    {
        var files = new NinePSharp.Fog.Kernel.Tests.Support.OpenCounter();
        var kernel = new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root, "none");
        Process init = await kernel.BootAsync();
        int srvFile = await init.CreateAsync("/srv/s", NinePConstants.OWRITE, 0b110_110_110);
        int data = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);
        int before = files.Open;
        byte[] number = System.Text.Encoding.ASCII.GetBytes(data.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await init.WriteAsync(srvFile, number);
        await Assert.ThrowsAsync<SyscallException>(() => init.WriteAsync(srvFile, number).AsTask());

        await init.CloseAsync(data);
        await init.RemoveAsync("/srv/s");
        Assert.Equal(before - 1, files.Open);
    }
}
