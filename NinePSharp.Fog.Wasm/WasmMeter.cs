namespace NinePSharp.Fog.Wasm;

// The process's counters under meter=fog-host-io-v1. A call is counted before it is validated, so
// an invalid call still consumes a unit; bytes are counted after the range is validated and before
// the kernel call. Exhaustion ends the process with the status the profile names.
internal sealed class WasmMeter(WasmLimits limits)
{
    private long calls;
    private long bytes;

    public void Call()
    {
        if (++calls > limits.HostCalls)
        {
            throw new WasmLimitException("host-call-limit");
        }
    }

    public void Bytes(ulong count)
    {
        if (count > (ulong)Math.Max(0, limits.IoBytes - bytes))
        {
            throw new WasmLimitException("io-limit");
        }

        bytes += (long)count;
    }
}
