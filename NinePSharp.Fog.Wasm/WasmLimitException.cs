namespace NinePSharp.Fog.Wasm;

internal sealed class WasmLimitException(string status) : Exception
{
    public string Status { get; } = status;
}
