using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Gefs.Tests;

public sealed class LibtabRecordTests
{
    [Fact]
    public async Task ALibtabRecordFileSurvivesARebootOverTheBlockStore()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fog-record-{Guid.NewGuid():N}");
        byte[] record = Encoding.UTF8.GetBytes(
            "schema=fogresume-v1\n\tcol=run\n\tcol=status\n\nrun=resume\n\tstatus=open\n");
        try
        {
            using (GefsServer server = GefsServer.Create(path, 512, 1, "adm", (user, group) => user == group, TimeProvider.System))
            {
                GefsFs files = server.Attach("main", "adm");
                Process init = await BootAsync(files);
                int fd = await init.CreateAsync("/resume.rec", NinePConstants.OWRITE, 0b110_110_110);
                await init.WriteAsync(fd, record);
                await init.SyncAsync(fd);
                await init.CloseAsync(fd);
            }

            using (GefsServer server = GefsServer.Open(path, (user, group) => user == group, TimeProvider.System))
            {
                GefsFs files = server.Attach("main", "adm");
                Process init = await BootAsync(files);
                int fd = await init.OpenAsync("/resume.rec", NinePConstants.OREAD);
                Assert.Equal(record, (await init.ReadAsync(fd, 4096)).ToArray());
                await init.CloseAsync(fd);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static Task<Process> BootAsync(GefsFs files)
        => new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root, "adm").BootAsync();
}
