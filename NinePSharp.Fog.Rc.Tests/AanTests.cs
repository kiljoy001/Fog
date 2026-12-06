using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Rc.Tests.Support;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// aan(8) client and server over a loopback call: what the client is given on its input
// comes out of the server's output, and the reverse.
public sealed class AanTests : IAsyncLifetime
{
    private FogKernel kernel = null!;
    private Process init = null!;

    public async Task InitializeAsync()
    {
        kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(Commands.Commands.All), "glenda");
        init = await kernel.BootAsync();
        for (int i = 0; i < 3; i++)
        {
            await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        }
    }

    public Task DisposeAsync()
    {
        foreach (Process process in kernel.Processes.Values)
        {
            process.Kill();
        }

        return Task.CompletedTask;
    }

    [Fact(Timeout = 30000)]
    public async Task ClientAndServerCarryBothDirections()
    {
        (int ctl, string dir) = await Net.AnnounceAsync(init, "tcp!127.0.0.1!0");
        string local = await ReadFileAsync(init, $"{dir}/local");
        string address = "tcp!" + local.Trim();

        (int serverInRead, int serverInWrite) = await init.PipeAsync();
        (int serverOutRead, int serverOutWrite) = await init.PipeAsync();
        (int clientInRead, int clientInWrite) = await init.PipeAsync();
        (int clientOutRead, int clientOutWrite) = await init.PipeAsync();

        init.Fork(
            RforkFlags.Proc | RforkFlags.Fdg,
            async child =>
            {
                await child.DupAsync(serverInRead, 0);
                await child.DupAsync(serverOutWrite, 1);
                await child.CloseAsync(serverInRead);
                await child.CloseAsync(serverOutWrite);
                await child.ExecAsync("/bin/aan", ["aan", dir]);
            });

        init.Fork(
            RforkFlags.Proc | RforkFlags.Fdg,
            async child =>
            {
                await child.DupAsync(clientInRead, 0);
                await child.DupAsync(clientOutWrite, 1);
                await child.CloseAsync(clientInRead);
                await child.CloseAsync(clientOutWrite);
                await child.ExecAsync("/bin/aan", ["aan", "-c", address]);
            });

        await init.CloseAsync(ctl);
        await init.WriteAsync(clientInWrite, "hello aan\n"u8.ToArray());
        Assert.Equal("hello aan\n", Encoding.UTF8.GetString((await init.ReadAsync(serverOutRead, 64)).Span));

        await init.WriteAsync(serverInWrite, "back\n"u8.ToArray());
        Assert.Equal("back\n", Encoding.UTF8.GetString((await init.ReadAsync(clientOutRead, 64)).Span));
    }

    private static async Task<string> ReadFileAsync(Process process, string path)
    {
        int fd = await process.OpenAsync(path, NinePConstants.OREAD);
        ReadOnlyMemory<byte> read = await process.ReadAsync(fd, 256);
        await process.CloseAsync(fd);
        return Encoding.UTF8.GetString(read.Span);
    }
}
