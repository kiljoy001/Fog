using System.Net;
using System.Net.Sockets;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;
using Xunit;
using Xunit.Abstractions;

namespace NinePSharp.Fog.Dis.Tests;

// Inferno's own programs, unchanged, from a purgatorio tree's dis directory installed as the
// kernel's /dis: sh and the commands it runs, as Inferno's emu runs them. The tree is
// PURGATORIO_DIS, or ~/Repo/purgatorio/dis; without one the tests have nothing to run and pass.
public sealed class InfernoTreeTests(ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);
    private static readonly string Tree = Environment.GetEnvironmentVariable("PURGATORIO_DIS")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Repo", "purgatorio", "dis");

    private FogKernel kernel = null!;
    private Process init = null!;

    public async Task InitializeAsync()
    {
        kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda", loaders: new DisLoader().LoadAsync);
        init = await kernel.BootAsync();
        for (int i = 0; i < 3; i++)
        {
            await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        }

        if (Directory.Exists(Tree))
        {
            await InstallAsync(Tree, "/dis");
        }

        foreach (string dir in (string[])["/tmp", "/n", "/chan", "/env"])
        {
            await MkdirAsync(dir);
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ShRunsACommand()
    {
        if (!Directory.Exists(Tree))
        {
            return;
        }

        (string said, string status) = await RunAsync("/dis/sh.dis", "sh", "-c", "echo hello from inferno");
        Assert.Equal(("hello from inferno\n", string.Empty), (said, status));
    }

    [Theory]
    [InlineData("echo one two | wc -w", "      2\n")]
    [InlineData("echo text > /tmp/f; cat /tmp/f", "text\n")]
    [InlineData("echo a >> /tmp/g; echo b >> /tmp/g; cat /tmp/g", "a\nb\n")]
    [InlineData("mkdir /tmp/d; echo x > /tmp/d/y; ls /tmp/d", "/tmp/d/y\n")]
    [InlineData("x=hello; echo $x world", "hello world\n")]
    [InlineData("load std; for i in 1 2 3 { echo $i }", "1\n2\n3\n")]
    [InlineData("echo $#*", "0\n")]
    [InlineData("cd /tmp; echo z > here; cat /tmp/here", "z\n")]
    [InlineData("{echo b; echo a} | sort", "a\nb\n")]
    [InlineData("{echo inner} | cat", "inner\n")]
    [InlineData("echo `{echo quoted}", "quoted\n")]
    [InlineData("load std; and {echo one} {echo two}", "one\ntwo\n")]
    [InlineData("load std; rescue fail:* {echo rescued $exception} {raise fail:oops}; echo after", "rescued fail:oops\nafter\n")]
    [InlineData("echo hi > /tmp/s; grep hi /tmp/s", "hi\n")]
    [InlineData("echo -n no newline", "no newline")]
    [InlineData("sleep 0; echo slept", "slept\n")]
    [InlineData("date > /dev/null; echo dated", "dated\n")]
    public async Task ShRunsAScript(string script, string expected)
    {
        if (!Directory.Exists(Tree))
        {
            return;
        }

        (string said, string status) = await RunAsync("/dis/sh.dis", "sh", "-c", script);
        Assert.Equal((expected, string.Empty), (said, status));
    }

    // purgatorio's agent, its namespace self test as appl/agent/test/run.sh checks it: the agent
    // makes a private root with pctl(NEWNS), mounts /work, /dis and /lib from its own exports,
    // and runs its tools in it.
    [Fact]
    public async Task TheAgentsSelfTestPasses()
    {
        if (!File.Exists(Path.Combine(Tree, "agent.dis")))
        {
            return;
        }

        await MkdirAsync("/lib");
        await MkdirAsync("/tmp/agent-src");
        int fd = await init.CreateAsync("/tmp/agent-src/seed.txt", NinePConstants.OWRITE, 0b110_110_100);
        await init.WriteAsync(fd, "seed\n"u8.ToArray());
        await init.CloseAsync(fd);

        // As under Inferno's emu, the run goes on after the test is done, its earlier commands'
        // two-minute timers still asleep, so it is killed then, as run.sh's timeout kills emu.
        (string said, _) = await RunAsync("/dis/agent.dis", ["agent", "-S", "-s", "/tmp/agent-src", "-n", "selftest"], until: "selftest: done\n");
        foreach (string line in (string[])["namespace root listing", "write /work/PROBE ok", "shell-ok", "gamma beta gamma", "MREADONLY enforced", "timeout after 1s"])
        {
            Assert.Contains(line, said);
        }

        Assert.Matches("/n/host.*denied", said);
    }

    // The agent's two-turn tool call as run.sh checks it, against purgatorio's llm9p bridge in its
    // mock mode, which asks for a write and then answers that the tool ran: the bridge, dialled
    // on the host's network, is mounted at /tmp/llm, which the agent re-exports into its own root
    // as /n/llm.
    [Fact]
    public async Task TheAgentRunsAToolCallTheModelAsksFor()
    {
        string bridge = Environment.GetEnvironmentVariable("LLM9P")
            ?? Path.Combine(Tree, "..", "appl", "agent", "host", "llm9p");
        if (!File.Exists(Path.Combine(Tree, "agent.dis")) || !File.Exists(bridge))
        {
            return;
        }

        int port = FreePort();
        using var mock = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(bridge, ["-l", $"tcp!127.0.0.1!{port}", "--mock"])
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        })!;
        try
        {
            await ListeningAsync(port);
            await MkdirAsync("/lib");
            await MkdirAsync("/tmp/llm");
            await MkdirAsync("/tmp/agent-src");
            int fd = await init.CreateAsync("/tmp/agent-src/seed.txt", NinePConstants.OWRITE, 0b110_110_100);
            await init.WriteAsync(fd, "seed\n"u8.ToArray());
            await init.CloseAsync(fd);
            await init.MountAsync(await Net.DialAsync(init, $"tcp!127.0.0.1!{port}"), -1, "/tmp/llm", MountFlags.Replace, string.Empty);

            (string said, _) = await RunAsync("/dis/agent.dis", ["agent", "-s", "/tmp/agent-src", "-t", "writenote", "-n", "run", "-l", "/tmp/llm"], until: "mock: the tool ran");
            Assert.Contains("[run] mock: the tool ran", said);
            Assert.Contains("tool write: wrote", await ReadAsync("/tmp/agents/run/transcript.jsonl"));
            Assert.Equal("written by the mock model\n", await ReadAsync("/tmp/agents/run/work/notes/MOCK.txt"));
        }
        finally
        {
            mock.Kill();
            await mock.WaitForExitAsync();
        }
    }

    [Fact]
    public async Task AnUncaughtRaiseEndsShWithItsFailure()
    {
        if (!Directory.Exists(Tree))
        {
            return;
        }

        (string said, string status) = await RunAsync("/dis/sh.dis", "sh", "-c", "load std; {raise fail:oops}; echo not reached");
        Assert.Equal(string.Empty, said);
        Assert.EndsWith(": fail:oops", status);
    }

    internal static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // The bridge takes calls once it has bound its port.
    private static async Task ListeningAsync(int port)
    {
        for (int tries = 0; ; tries++)
        {
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port);
                return;
            }
            catch (SocketException) when (tries < 50)
            {
                await Task.Delay(100);
            }
        }
    }

    private Task<(string Out, string Status)> RunAsync(string path, params string[] argv) => RunAsync(path, argv, until: null);

    // The program run with its output on a pipe, read until it ends or, with until, until it says
    // that, when it is killed.
    private async Task<(string Out, string Status)> RunAsync(string path, string[] argv, string? until)
    {
        var (first, second) = await init.PipeAsync();
        var started = new TaskCompletionSource<Process>(TaskCreationOptions.RunContinuationsAsynchronously);
        long pid = init.Fork(RforkFlags.Fdg, async process =>
        {
            started.SetResult(process);
            await process.DupAsync(first, 1);
            await process.DupAsync(first, 2);
            await process.CloseAsync(first);
            await process.CloseAsync(second);
            await process.ExecAsync(path, argv);
        });
        await init.CloseAsync(first);
        var said = new StringBuilder();
        try
        {
            for (ReadOnlyMemory<byte> block; !(block = await init.ReadAsync(second, 8192).AsTask().WaitAsync(Bound)).IsEmpty;)
            {
                said.Append(Encoding.UTF8.GetString(block.Span));
                if (until is not null && said.ToString().Contains(until, StringComparison.Ordinal))
                {
                    (await started.Task).Kill();
                    break;
                }
            }
        }
        catch (TimeoutException)
        {
            output.WriteLine($"{string.Join(' ', argv)} timed out, having said:\n{said}");
            throw;
        }

        await init.CloseAsync(second);
        Waitmsg w;
        do
        {
            w = await init.WaitAsync().WaitAsync(Bound);
        }
        while (w.Pid != pid);
        output.WriteLine($"{string.Join(' ', argv)} -> [{w.Message}]\n{said}");
        return (said.ToString(), w.Message);
    }

    private async Task<string> ReadAsync(string path)
    {
        int fd = await init.OpenAsync(path, NinePConstants.OREAD);
        var text = new StringBuilder();
        for (ReadOnlyMemory<byte> block; !(block = await init.ReadAsync(fd, 8192)).IsEmpty;)
        {
            text.Append(Encoding.UTF8.GetString(block.Span));
        }

        await init.CloseAsync(fd);
        return text.ToString();
    }

    private async Task InstallAsync(string from, string to)
    {
        await MkdirAsync(to);
        foreach (string file in Directory.GetFiles(from, "*.dis"))
        {
            int fd = await init.CreateAsync($"{to}/{Path.GetFileName(file)}", NinePConstants.OWRITE, 0b111_111_101);
            await init.WriteAsync(fd, await File.ReadAllBytesAsync(file));
            await init.CloseAsync(fd);
        }

        foreach (string dir in Directory.GetDirectories(from))
        {
            await InstallAsync(dir, $"{to}/{Path.GetFileName(dir)}");
        }
    }

    private async Task MkdirAsync(string path)
    {
        try
        {
            await init.CloseAsync(await init.CreateAsync(path, NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_101));
        }
        catch (SyscallException)
        {
            // There already.
        }
    }
}
