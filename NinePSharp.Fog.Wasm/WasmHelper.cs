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
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, System.Diagnostics.Process> Running = new();

    // Test observation hook: the helpers this process started and has not reaped.
    internal static IReadOnlyCollection<int> RunningIds => Running.Keys.ToArray();

    // Test teardown: a scenario that fails before its wait must not leave its helper behind.
    public static void KillAll()
    {
        foreach (System.Diagnostics.Process helper in Running.Values)
        {
            try
            {
                helper.Kill(entireProcessTree: true);
                helper.WaitForExit(1000);
            }
            catch (InvalidOperationException)
            {
            }
        }

        Running.Clear();
    }

    public static async Task<string> RunAsync(KernelProcess process, byte[] image, IReadOnlyList<string> argv, string helperPath, WasmLimits? limits = null)
    {
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var directories = new HeldDirectories(process);
        await directories.FindPreopensAsync();
        byte[] spec = Spec(image, argv, await EnvironmentAsync(process), directories.Preopens);
        int[] pair = SocketPair();
        int[] parentPipe = ParentPipe();
        ClearCloseOnExec(pair[1]);
        ClearCloseOnExec(parentPipe[0]);
        Fcntl(parentPipe[1], 2, Fcntl(parentPipe[1], 1, 0) | 1);
        using var parentHandle = new SafeSocketHandle((IntPtr)pair[0], ownsHandle: true);
        using var parent = new Socket(parentHandle);
        await using var stream = new NetworkStream(parent, ownsSocket: false);
        var server = new WasmNinePServer(process, spec, token, limits);
        using var stop = new CancellationTokenSource();
        Task serving = server.ServeAsync(stream, stop.Token);

        string[] helperArgs =
        [
            helperPath, "--fd", pair[1].ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--token", token,
            "--parent-fd", parentPipe[0].ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--parent", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ];
        using var helper = System.Diagnostics.Process.Start(new ProcessStartInfo("dotnet", helperArgs)
        {
            UseShellExecute = false,
            RedirectStandardError = true,
        }) ?? throw new SyscallException(Errors.BadExec);
        CloseNative(pair[1]);
        CloseNative(parentPipe[0]);
        Running[helper.Id] = helper;
        process.SetReaper(async _ =>
        {
            try
            {
                helper.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }

            Task exited = helper.WaitForExitAsync();
            if (await Task.WhenAny(exited, Task.Delay(TimeSpan.FromSeconds(2))) != exited)
            {
                throw new TimeoutException("the guest helper did not exit within the reap bound");
            }
        });

        Task<string> errorTask = helper.StandardError.ReadToEndAsync();
        Task exited = helper.WaitForExitAsync();
        if (limits?.WallTime is { } wall)
        {
            if (await Task.WhenAny(exited, Task.Delay(wall)) != exited)
            {
                await process.ReapAsync("timeout");
            }
        }

        string error = await errorTask;
        await exited;
        Running.TryRemove(helper.Id, out _);
        CloseNative(parentPipe[1]);
        stop.Cancel();
        parent.Dispose();
        await stream.DisposeAsync();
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

    private static async Task<IReadOnlyList<string>> EnvironmentAsync(KernelProcess process)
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
        if (SocketPairNative(1, 1, 0, pair) != 0)
        {
            throw new SyscallException("socketpair");
        }

        return pair;
    }

    private static int[] ParentPipe()
    {
        int[] pair = new int[2];
        if (PipeNative(pair) != 0)
        {
            throw new SyscallException("pipe");
        }

        return pair;
    }

    private static void ClearCloseOnExec(int fd) => Fcntl(fd, 2, Fcntl(fd, 1, 0) & ~1);

    [DllImport("libc", EntryPoint = "pipe", SetLastError = true)]
    private static extern int PipeNative(int[] pair);

    [DllImport("libc", EntryPoint = "socketpair", SetLastError = true)]
    private static extern int SocketPairNative(int domain, int type, int protocol, int[] pair);

    [DllImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static extern int Fcntl(int fd, int command, int argument);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int CloseNative(int fd);
}
