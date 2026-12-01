using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NinePSharp.Fog.Wasm.Helper;

// fog-wasm-helper: runs one guest module for one virtual Fog process. It has no host path to the
// module or its files; everything crosses the private 9P channel opened on the descriptor the
// kernel passed in argv. The same binary has a host-for-test mode used to prove parent death ends
// a sleeping helper.
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Contains("--host-for-test"))
        {
            return HostForTest();
        }

        int? fd = null;
        int? parentFd = null;
        int? parentPid = null;
        string? token = null;
        bool sleep = args.Contains("--test-sleep");
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--fd" when i + 1 < args.Length && int.TryParse(args[++i], out int given):
                    fd = given;
                    break;
                case "--parent-fd" when i + 1 < args.Length && int.TryParse(args[++i], out int parent):
                    parentFd = parent;
                    break;
                case "--parent" when i + 1 < args.Length && int.TryParse(args[++i], out int pid):
                    parentPid = pid;
                    break;
                case "--token" when i + 1 < args.Length:
                    token = args[++i];
                    break;
            }
        }

        if (parentFd is not null && parentPid is not null)
        {
            ParentGuard.Start(parentFd.Value, parentPid.Value);
        }

        if (sleep)
        {
            Thread.Sleep(Timeout.Infinite);
            return 0;
        }

        if (fd is null || token is null)
        {
            Console.Error.WriteLine("usage: fog-wasm-helper --fd N --token TOKEN [--parent-fd N --parent PID]");
            return 2;
        }

        using var handle = new SafeSocketHandle((IntPtr)fd.Value, ownsHandle: true);
        using var socket = new Socket(handle);
        await using var stream = new NetworkStream(socket, ownsSocket: false);
        return await Helper.RunAsync(stream, token);
    }

    // Starts a child helper that sleeps, prints its pid, and waits to be killed. The child holds
    // only the read end of the parent pipe; the host holds the write end.
    private static int HostForTest()
    {
        int[] pair = new int[2];
        if (Pipe(pair) != 0)
        {
            return 2;
        }

        Fcntl(pair[1], 2, Fcntl(pair[1], 1, 0) | 1);
        string self = Assembly.GetExecutingAssembly().Location;
        string[] childArgs =
        [
            self, "--test-sleep", "--parent-fd", pair[0].ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--parent", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ];
        using Process child = Process.Start(new ProcessStartInfo("dotnet", childArgs) { UseShellExecute = false })!;
        Console.WriteLine(child.Id);
        Console.Out.Flush();
        Thread.Sleep(Timeout.Infinite);
        return 0;
    }

    [DllImport("libc", EntryPoint = "pipe")]
    private static extern int Pipe(int[] pair);

    [DllImport("libc", EntryPoint = "fcntl")]
    private static extern int Fcntl(int fd, int command, int argument);
}
