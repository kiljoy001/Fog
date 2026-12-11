using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace NinePSharp.Fog.Wasm.Helper;

// A helper dies with the process that started it. PR_SET_PDEATHSIG is the first guard; the pipe is
// the guard when the kernel does not deliver it: the parent keeps the write end, so EOF means the
// host is gone even when the guest is spinning in JIT code.
internal static class ParentGuard
{
    private const int ParentDeathSignal = 1;
    private const int Sigkill = 9;

    public static void Start(int fd, int parentPid)
    {
        _ = Prctl(ParentDeathSignal, Sigkill, 0, 0, 0);
        if (GetPpid() != parentPid)
        {
            Environment.Exit(137);
            return;
        }

        var watch = new Thread(() =>
        {
            using var stream = new FileStream(new SafeFileHandle((IntPtr)fd, ownsHandle: true), FileAccess.Read);
            _ = stream.ReadByte();
            Environment.Exit(137);
        })
        {
            IsBackground = true,
            Name = "fog-wasm-parent",
        };
        watch.Start();
    }

    [DllImport("libc", EntryPoint = "prctl", SetLastError = true)]
    private static extern int Prctl(int option, int arg2, int arg3, int arg4, int arg5);

    [DllImport("libc", EntryPoint = "getppid")]
    private static extern int GetPpid();
}
