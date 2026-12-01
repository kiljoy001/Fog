using System.Net.Sockets;
using Microsoft.Win32.SafeHandles;

namespace NinePSharp.Fog.Wasm.Helper;

// fog-wasm-helper: runs one guest module for one virtual Fog process. It has no host path to the
// module or its files; everything crosses the private 9P channel opened on the descriptor the
// kernel passed in argv.
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        int? fd = null;
        string? token = null;
        for (int i = 0; i + 1 < args.Length; i += 2)
        {
            if (args[i] == "--fd" && int.TryParse(args[i + 1], out int given))
            {
                fd = given;
            }
            else if (args[i] == "--token")
            {
                token = args[i + 1];
            }
        }

        if (fd is null || token is null)
        {
            Console.Error.WriteLine("usage: fog-wasm-helper --fd N");
            return 2;
        }

        using var handle = new SafeSocketHandle((IntPtr)fd.Value, ownsHandle: true);
        using var socket = new Socket(handle);
        await using var stream = new NetworkStream(socket, ownsSocket: false);
        return await Helper.RunAsync(stream, token);
    }
}
