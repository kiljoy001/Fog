using NinePSharp.Fog.Dis;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fuzzer;

// A Dis module image, parsed and checked as exec loads it (fog-v1-profiles/Dis.md): it is a command
// or refused with "exec header invalid", and fails no other way. Nothing admitted is run.
public static class FogDisFuzz
{
    public static void Run(Stream input)
    {
        byte[] buffer = new byte[65536];
        int length = input.ReadAtLeast(buffer, buffer.Length, false);
        try
        {
            DisLoader.Parse(buffer[..length], "/bin/fuzz");
        }
        catch (SyscallException refused) when (refused.Message == "exec header invalid")
        {
        }
    }
}
