namespace NinePSharp.Fog.Wasm;

// What a WASM process may do before its meter ends it: one unit per host call and one per byte of
// a validated buffer. Counters never reset. The loader supplies these; the operator's runtime lock
// is wired in a later slice.
public readonly record struct WasmLimits(long HostCalls = long.MaxValue, long IoBytes = long.MaxValue, int ConcurrentProcesses = 0, TimeSpan? WallTime = null)
{
    public static WasmLimits Unlimited { get; } = new(long.MaxValue, long.MaxValue, 0);
}
