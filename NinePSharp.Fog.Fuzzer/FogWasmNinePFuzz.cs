using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;

namespace NinePSharp.Fuzzer;

// Frames of the helper's private 9P server, parsed and dispatched against a booted process. The
// server answers errors for bad input; an escaping exception is a finding.
public static class FogWasmNinePFuzz
{
    private static readonly Process Init = FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync().GetAwaiter().GetResult();

    public static void Run(Stream input)
    {
        byte[] buffer = new byte[65536];
        int length = input.ReadAtLeast(buffer, buffer.Length, false);
        var server = new WasmNinePServer(Init, [], "fog");
        int at = 0;
        while (at + 7 <= length)
        {
            uint size = BitConverter.ToUInt32(buffer, at);
            if (size < 7 || size > length - at)
            {
                return;
            }

            server.DispatchForFuzz(buffer.AsSpan(at, (int)size).ToArray()).GetAwaiter().GetResult();
            at += (int)size;
        }
    }
}
