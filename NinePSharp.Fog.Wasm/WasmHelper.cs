using System.Buffers.Binary;
using System.Diagnostics;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;
using KernelProcess = NinePSharp.Fog.Kernel.Process;

namespace NinePSharp.Fog.Wasm;

// Starts one helper OS process for one virtual process, serves its private 9P channel, and waits for
// it. The helper has no host path to the module or the guest's files.
internal static class WasmHelper
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Collections.Concurrent.ConcurrentDictionary<int, System.Diagnostics.Process>> Running = new(StringComparer.Ordinal);

    // Test observation hook: the helpers this process started and has not reaped.
    internal static IReadOnlyCollection<int> RunningIds
        => Running.Values.SelectMany(helpers => helpers.Keys).ToArray();

    /// <summary>Gets the helper PIDs one owner still has, for silo-isolation tests.</summary>
    internal static IReadOnlyCollection<int> RunningIdsOf(string owner)
        => Running.TryGetValue(owner, out System.Collections.Concurrent.ConcurrentDictionary<int, System.Diagnostics.Process>? helpers)
            ? helpers.Keys.ToArray()
            : [];

    // Test teardown: a scenario that fails before its wait must not leave its helper behind.
    internal static async Task KillAllAsync()
    {
        foreach (string owner in Running.Keys.ToArray())
        {
            try
            {
                await KillSiloAsync(owner, TimeSpan.FromSeconds(2));
            }
            catch (TimeoutException)
            {
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>Kills every helper owned by one silo and waits for exit with a bound.</summary>
    internal static async Task KillSiloAsync(string owner, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (!Running.TryRemove(owner, out System.Collections.Concurrent.ConcurrentDictionary<int, System.Diagnostics.Process>? helpers))
        {
            return;
        }

        System.Diagnostics.Process[] killed = helpers.Values.ToArray();
        foreach (System.Diagnostics.Process helper in killed)
        {
            Kill(helper);
        }

        Task exited = Task.WhenAll(killed.Select(helper => WaitForExitAsync(helper, cancellationToken)));

        // Stryker disable once Block : Kill(helper) sends SIGKILL before this wait, so no test can make the bound elapse
        if (await Task.WhenAny(exited, Task.Delay(timeout, cancellationToken)) != exited)
        {
            // Stryker disable once Statement, String : Kill(helper) sends SIGKILL before this wait, so a local helper exits before any caller-supplied bound can elapse; the timeout is a defensive fence for a stuck kernel reap
            throw new TimeoutException($"helpers owned by {owner} did not exit within {timeout}");
        }

        // Stryker disable once Statement : Kill(helper) runs before this wait; the wait observes the dead process (completed) or catches InvalidOperationException, so the completed exited task cannot fault here; AWaitOnACancelledTokenThrows covers the wait itself
        await exited;
    }

    internal static void AddRunning(string owner, System.Diagnostics.Process helper)
        => Running.GetOrAdd(owner, _ => new System.Collections.Concurrent.ConcurrentDictionary<int, System.Diagnostics.Process>())[helper.Id] = helper;

    internal static void RemoveRunning(string owner, int id)
    {
        if (Running.TryGetValue(owner, out System.Collections.Concurrent.ConcurrentDictionary<int, System.Diagnostics.Process>? helpers))
        {
            helpers.TryRemove(id, out _);

            // Stryker disable once Block : RunningIds and RunningIdsOf project helper ids, so an empty inner dictionary contributes nothing; KillSiloAsync/KillAllAsync remove the owner and iterate zero processes, and AddRunning reuses it
            if (helpers.IsEmpty)
            {
                Running.TryRemove(owner, out _);
            }
        }
    }

    internal static void Kill(System.Diagnostics.Process helper)
    {
        try
        {
            helper.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
        }
    }

    internal static async Task WaitForExitAsync(System.Diagnostics.Process helper, CancellationToken cancellationToken)
    {
        try
        {
            await helper.WaitForExitAsync(cancellationToken);
        }
        catch (InvalidOperationException)
        {
        }
    }

    internal static async Task<string> RunAsync(KernelProcess process, byte[] image, IReadOnlyList<string> argv, string helperPath, string owner, WasmLimits? limits = null, CancellationToken cancellationToken = default, Func<Stream, CancellationToken, Task>? serve = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var directories = new HeldDirectories(process);
        await directories.FindPreopensAsync();
        byte[] spec = Spec(image, argv, await EnvironmentAsync(process), directories.Preopens);
        int[] pair = SocketPair();
        int[] parentPipe = ParentPipe();

        // Stryker disable once Statement : pipe(2) and socketpair(2) do not set FD_CLOEXEC on this target; the child-inherits tests prove the child got both descriptors
        ClearCloseOnExec(pair[1]);

        // Stryker disable once Statement : the parent-pipe read end is created without FD_CLOEXEC on this target; the parent-pipe test proves the child got it
        ClearCloseOnExec(parentPipe[0]);
        Fcntl(parentPipe[1], 2, Fcntl(parentPipe[1], 1, 0) | 1);

        // Stryker disable once Boolean : the Socket created from this handle owns and closes the same descriptor; ownsHandle only controls a second close
        using var parentHandle = new SafeSocketHandle((IntPtr)pair[0], ownsHandle: true);
        using var parent = new Socket(parentHandle);

        // Stryker disable once Boolean : NetworkStream does not own the socket; the enclosing Socket does
        await using var stream = new NetworkStream(parent, ownsSocket: false);
        var server = new WasmNinePServer(process, spec, token, limits);
        using var stop = new CancellationTokenSource();
        Task serving = serve is null ? server.ServeAsync(stream, stop.Token) : serve(stream, stop.Token);

        using var helper = StartHelper(HelperArguments(helperPath, pair[1], token, parentPipe[0]));
        CloseNative(pair[1]);
        CloseNative(parentPipe[0]);
        AddRunning(owner, helper);
        using CancellationTokenRegistration cancellation = cancellationToken.Register(() => Kill(helper));
        SetReaper(process, helper);

        Task<string> errorTask = helper.StandardError.ReadToEndAsync();
        Task exited = helper.WaitForExitAsync();
        await AwaitExitAsync(process, exited, limits);

        string error = await errorTask;
        await exited;
        RemoveRunning(owner, helper.Id);
        CloseNative(parentPipe[1]);
        stop.Cancel();

        // The socket is closed only once the serving has ended: the server may be about to read it,
        // and a socket closed under it would fail a program that ended well.
        await serving.WaitAsync(TimeSpan.FromSeconds(5));
        return Status(process.IsReaped(), helper.ExitCode, error);
    }

    // The status of one helper run. A reaped process keeps kill whatever the helper's exit says;
    // a late trap from a 9P call the reap interrupted must not replace it.
    internal static string Status(bool reaped, int exitCode, string error)
    {
        if (reaped)
        {
            return "kill";
        }

        if (exitCode == 125 && error.StartsWith("wasm-limit: ", StringComparison.Ordinal))
        {
            return error["wasm-limit: ".Length..].TrimEnd();
        }

        if (exitCode == 134 && error.StartsWith("wasm-trap: ", StringComparison.Ordinal))
        {
            return error.TrimEnd();
        }

        return exitCode == 0 ? string.Empty : $"wasm-exit {exitCode}";
    }

    internal static void ClearCloseOnExec(int fd) => Fcntl(fd, 2, Fcntl(fd, 1, 0) & ~1);

    internal static async Task<IReadOnlyList<string>> EnvironmentAsync(KernelProcess process)
    {
        int directory = await process.OpenAsync("/env", NinePConstants.OREAD);
        var environment = new List<string>();
        foreach (Stat entry in await process.DirReadAsync(directory))
        {
            int fd = await process.OpenAsync($"/env/{entry.Name}", NinePConstants.OREAD);
            environment.Add($"{entry.Name}={Encoding.UTF8.GetString((await process.ReadAsync(fd, (int)entry.Length)).Span)}");
            await process.CloseAsync(fd);
        }

        await process.CloseAsync(directory);
        return environment;
    }

    // The helper's arguments: its 9P socket, the token Attach must name, its pipe back to this
    // process, and this process's pid.
    private static string[] HelperArguments(string helperPath, int socket, string token, int parent)
        =>
        [
            helperPath, "--fd", socket.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--token", token,
            "--parent-fd", parent.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--parent", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ];

    private static System.Diagnostics.Process StartHelper(string[] arguments)
        => System.Diagnostics.Process.Start(new ProcessStartInfo("dotnet", arguments)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
        }) ?? throw new SyscallException(Errors.BadExec);

    // A kill ends the helper's tree; the reap waits no longer than its bound for the helper to go.
    private static void SetReaper(KernelProcess process, System.Diagnostics.Process helper)
        => process.SetReaper(async _ =>
        {
            try
            {
                // Stryker disable once Boolean : the helper is a single dotnet process and starts no child; process and tree kill are the same
                helper.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            Task exited = helper.WaitForExitAsync();

            // Stryker disable once Block : Kill(helper) sends SIGKILL before this wait, so no test can make the bound elapse
            if (await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(2))) != exited)
            {
                // Stryker disable once Statement, String : Kill(helper) sends SIGKILL before this wait, so a local helper exits within the bound unless the kernel fails to reap it; the timeout is a defensive fence
                throw new TimeoutException("the guest helper did not exit within the reap bound");
            }
        });

    // A wall-time limit reaps the guest if its helper outlives it.
    private static async Task AwaitExitAsync(KernelProcess process, Task exited, WasmLimits? limits)
    {
        if (limits?.WallTime is { } wall && await Task.WhenAny(exited, Task.Delay(wall)) != exited)
        {
            await process.ReapAsync("timeout");
        }
    }

    private static byte[] Spec(byte[] image, IReadOnlyList<string> argv, IReadOnlyList<string> environment, IReadOnlyList<(int Fd, string Name)> preopens)
    {
        using var spec = new MemoryStream();
        spec.Write("FOGSPEC1"u8);
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(length, (uint)image.Length);
        spec.Write(length);
        spec.Write(image);
        WriteStrings(spec, argv);
        WriteStrings(spec, environment);
        WriteStrings(spec, [.. preopens.Select(preopen => preopen.Name)]);
        return spec.ToArray();
    }

    private static void WriteStrings(Stream stream, IReadOnlyList<string> values)
    {
        Span<byte> count = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(count, (ushort)values.Count);
        stream.Write(count);
        foreach (string value in values)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            BinaryPrimitives.WriteUInt16LittleEndian(count, (ushort)bytes.Length);
            stream.Write(count);
            stream.Write(bytes);
        }
    }

    private static int[] SocketPair()
    {
        int[] pair = new int[2];

        // Stryker disable once Block : socketpair only fails when the process exhausts descriptors
        if (SocketPairNative(1, 1, 0, pair) != 0)
        {
            // Stryker disable once Statement, String : socketpair only fails when the process exhausts descriptors, which the test process cannot bound without interfering with parallel tests
            throw new SyscallException("socketpair");
        }

        return pair;
    }

    private static int[] ParentPipe()
    {
        int[] pair = new int[2];

        // Stryker disable once Block : pipe only fails when the process exhausts descriptors
        if (PipeNative(pair) != 0)
        {
            // Stryker disable once Statement, String : pipe only fails when the process exhausts descriptors, which the test process cannot bound without interfering with parallel tests
            throw new SyscallException("pipe");
        }

        return pair;
    }

    [DllImport("libc", EntryPoint = "pipe", SetLastError = true)]
    private static extern int PipeNative(int[] pair);

    [DllImport("libc", EntryPoint = "socketpair", SetLastError = true)]
    private static extern int SocketPairNative(int domain, int type, int protocol, int[] pair);

    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static extern int Fcntl(int fd, int command, int argument);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int CloseNative(int fd);
}
