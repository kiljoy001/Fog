namespace NinePSharp.Fog.Wasm;

// The first WASI 0.2 CLI mappings: get-arguments lowers to list<string>, and stdout takes bytes
// from the guest. The component-level function signatures and the helper transport are wired in
// the interface slice.
internal static class WasiCli
{
    public static (int Pointer, int Length) Arguments(
        IReadOnlyList<string> arguments,
        CanonicalMemory memory,
        CanonicalMemory.Realloc realloc)
        => memory.LowerStringList(arguments, realloc);

    public static string[] LiftArguments(CanonicalMemory memory, int pointer, int length)
        => memory.LiftStringList(pointer, length);

    public static void WriteStdout(Stream stdout, ReadOnlySpan<byte> bytes)
        => stdout.Write(bytes);
}
