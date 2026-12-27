using System.Globalization;
using System.Runtime.InteropServices;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using NinePSharp.Messages;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

/// <summary>The helper process inherits exactly the descriptors its parent guard and 9P channel need.</summary>
public sealed class WasmHelperProcessTests
{
    [Fact]
    public async Task TheHelperInheritsOnlyTheChildSocketEnd()
    {
        await WithHelperAsync("spin-ready", (owner, helper) =>
        {
            string fd = Arg(helper, "--fd");
            string target = Link(helper, fd);
            int inherited = Directory.GetFiles($"/proc/{helper}/fd")
                .Count(path => new FileInfo(path).LinkTarget == target);
            Assert.Equal(1, inherited);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task TheHelperArgsNameTheParentAndParentFd()
    {
        await WithHelperAsync("spin-ready", (owner, helper) =>
        {
            string[] args = Cmdline(helper);
            int parentFd = Array.IndexOf(args, "--parent-fd");
            int parent = Array.IndexOf(args, "--parent");
            Assert.True(parentFd >= 0 && parentFd + 1 < args.Length);
            Assert.True(parent >= 0 && parent + 1 < args.Length);
            Assert.True(int.TryParse(args[parentFd + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fd) && fd >= 0);
            Assert.Equal(Environment.ProcessId.ToString(CultureInfo.InvariantCulture), args[parent + 1]);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task TheHelperInheritsOnlyTheParentPipeReadEnd()
    {
        await WithHelperAsync("spin-ready", (owner, helper) =>
        {
            string[] args = Cmdline(helper);
            int at = Array.IndexOf(args, "--parent-fd");
            string fd = args[at + 1];
            string target = new FileInfo($"/proc/{helper}/fd/{fd}").LinkTarget
                ?? throw new InvalidOperationException("the parent pipe read end has no target");
            int inherited = Directory.GetFiles($"/proc/{helper}/fd")
                .Count(path => new FileInfo(path).LinkTarget == target);
            Assert.Equal(1, inherited);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task AHelperThatEndsNaturallyUnregistersItself()
    {
        string owner = "process-natural-" + Guid.NewGuid().ToString("N");
        var (kernel, init) = await BootAsync(owner);
        await WriteAsync(init, "/bin/app", "hello");
        init.Fork(RforkFlags.Fdg, async process => await process.ExecAsync("/bin/app", ["app"]));

        await WaitForNoHelperAsync(owner);
        await init.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(WasmHelper.RunningIdsOf(owner));
    }

    [Fact]
    public async Task AHelperRunClosesTheHostParentPipeWriteEnd()
    {
        string? inode = null;
        await WithHelperAsync("spin-ready", (owner, helper) =>
        {
            string fd = Arg(helper, "--parent-fd");
            inode = Link(helper, fd);
            return Task.CompletedTask;
        });

        Assert.NotNull(inode);
        Assert.DoesNotContain(inode, HostLinks("pipe:"));
    }

    [Fact]
    public async Task AHelperRunClosesTheHostSocketEnd()
    {
        string? inode = null;
        await WithHelperAsync("spin-ready", (owner, helper) =>
        {
            string fd = Arg(helper, "--fd");
            inode = Link(helper, fd);
            return Task.CompletedTask;
        });

        Assert.NotNull(inode);
        Assert.DoesNotContain(inode, HostLinks("socket:"));
    }

    [Fact]
    public void ClearingCloseOnExecClearsTheFlag()
    {
        int[] fds = new int[2];
        Assert.Equal(0, Pipe(fds));
        try
        {
            Assert.Equal(0, Fcntl(fds[0], 2, Fcntl(fds[0], 1, 0) | 1));

            WasmHelper.ClearCloseOnExec(fds[0]);

            Assert.Equal(0, Fcntl(fds[0], 1, 0) & 1);
        }
        finally
        {
            _ = Close(fds[0]);
            _ = Close(fds[1]);
        }
    }

    [Fact]
    public async Task TheEnvironmentReadClosesItsDescriptors()
    {
        string owner = "process-env-" + Guid.NewGuid().ToString("N");
        var (_, init) = await BootAsync(owner);
        int env = await init.CreateAsync("/env/WASM_ENV", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(env, "x"u8.ToArray());
        await init.CloseAsync(env);
        int before = await FdCountAsync(init);

        IReadOnlyList<string> environment = await WasmHelper.EnvironmentAsync(init);

        int after = await FdCountAsync(init);
        Assert.Contains("WASM_ENV=x", environment);
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task RunAsyncWaitsForTheServingTask()
    {
        string owner = "process-serving-" + Guid.NewGuid().ToString("N");
        var (_, init) = await BootAsync(owner);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string> run = WasmHelper.RunAsync(
            init,
            Image("hello"),
            ["hello"],
            HelperPath(),
            owner,
            serve: async (_, _) =>
            {
                started.SetResult();
                await release.Task;
            });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForHelperAsync(owner);
        await WasmHelper.KillSiloAsync(owner, TimeSpan.FromSeconds(5));
        await Task.Delay(200);
        Assert.False(run.IsCompleted, "RunAsync returned before the serving task ended");
        release.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task RunAsyncCancelsTheServingTask()
    {
        string owner = "process-cancel-" + Guid.NewGuid().ToString("N");
        var (_, init) = await BootAsync(owner);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string> run = WasmHelper.RunAsync(
            init,
            Image("hello"),
            ["hello"],
            HelperPath(),
            owner,
            serve: async (_, token) =>
            {
                started.SetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                catch (OperationCanceledException)
                {
                }
            });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForHelperAsync(owner);
        await WasmHelper.KillSiloAsync(owner, TimeSpan.FromSeconds(5));
        await run.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task TheSocketStaysOpenUntilTheServingHasEnded()
    {
        string owner = "process-open-" + Guid.NewGuid().ToString("N");
        var (_, init) = await BootAsync(owner);
        int read = -1;
        Task<string> run = WasmHelper.RunAsync(
            init,
            Image("hello"),
            ["hello"],
            HelperPath(),
            owner,
            serve: async (stream, token) =>
            {
                await Task.Delay(Timeout.Infinite, token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
                await Task.Delay(100, CancellationToken.None);
                read = await stream.ReadAsync(new byte[1], CancellationToken.None);
            });
        await WaitForHelperAsync(owner);
        await WasmHelper.KillSiloAsync(owner, TimeSpan.FromSeconds(5));

        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(read >= 0);
    }

    private static async Task<int> FdCountAsync(Process process)
    {
        int fd = await process.OpenAsync("/fd", NinePConstants.OREAD);
        try
        {
            IReadOnlyList<Stat> entries = await process.DirReadAsync(fd);
            return entries.Count(entry => int.TryParse(entry.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out _));
        }
        finally
        {
            await process.CloseAsync(fd);
        }
    }

    private static async Task WithHelperAsync(string fixture, Func<string, int, Task> inspect)
    {
        string owner = "process-" + Guid.NewGuid().ToString("N");
        var (kernel, init) = await BootAsync(owner);
        await WriteAsync(init, "/bin/app", fixture);
        Process child = init.ForkProcess(RforkFlags.Fdg, async process => await process.ExecAsync("/bin/app", ["app"]));
        try
        {
            int helper = await WaitForHelperAsync(owner);
            await inspect(owner, helper);
        }
        finally
        {
            await KillAsync(owner, child, init);
        }
    }

    private static string HelperPath() => Path.Combine(AppContext.BaseDirectory, "fog-wasm-helper.dll");

    private static byte[] Image(string fixture)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture + ".wasm"));

    private static async Task KillAsync(string owner, Process child, Process init)
    {
        await WasmHelper.KillSiloAsync(owner, TimeSpan.FromSeconds(5));
        try
        {
            child.Kill();
            await init.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (SyscallException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        await Task.Delay(100);
    }

    private static async Task<(FogKernel Kernel, Process Init)> BootAsync(string owner)
    {
        var store = new RamFs("ram", "#R", "none", clock: TimeProvider.System);
        var loader = new WasmLoader(
            TimeProvider.System,
            helperPath: Path.Combine(AppContext.BaseDirectory, "fog-wasm-helper.dll"),
            owner: owner);
        var kernel = new FogKernel(new Dictionary<string, ProgramMain>(), store, store.Root, "none", loader.LoadAsync);
        Process init = await kernel.BootAsync();
        return (kernel, init);
    }

    private static async Task WriteAsync(Process init, string path, string fixture)
    {
        int fd = await init.CreateAsync(path, NinePConstants.OWRITE, 0b111_111_101);
        await init.WriteAsync(fd, await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture + ".wasm")));
        await init.CloseAsync(fd);
    }

    private static async Task<int> WaitForHelperAsync(string owner)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (WasmHelper.RunningIdsOf(owner).Cast<int?>().FirstOrDefault() is { } helper)
            {
                return helper;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"the helper for {owner} did not start");
        return 0;
    }

    private static async Task WaitForNoHelperAsync(string owner)
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            if (WasmHelper.RunningIdsOf(owner).Count == 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail($"the helper for {owner} did not unregister");
    }

    private static string Arg(int helper, string name)
    {
        string[] args = Cmdline(helper);
        int at = Array.IndexOf(args, name);
        Assert.True(at >= 0 && at + 1 < args.Length, $"the helper has no {name}");
        return args[at + 1];
    }

    private static string Link(int helper, string fd)
        => new FileInfo($"/proc/{helper}/fd/{fd}").LinkTarget
            ?? throw new InvalidOperationException($"the helper fd {fd} has no target");

    private static IReadOnlyList<string?> HostLinks(string prefix)
        => Directory.GetFiles("/proc/self/fd")
            .Select(path => new FileInfo(path).LinkTarget)
            .Where(target => target?.StartsWith(prefix, StringComparison.Ordinal) == true)
            .ToArray();

    private static string[] Cmdline(int helper)
        => File.ReadAllText($"/proc/{helper}/cmdline")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);

    [DllImport("libc", EntryPoint = "pipe", SetLastError = true)]
    private static extern int Pipe(int[] fds);

    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static extern int Fcntl(int fd, int command, int argument);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int Close(int fd);
}
