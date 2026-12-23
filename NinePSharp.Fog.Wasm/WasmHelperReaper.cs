using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Wasm;

/// <summary>Reaps the WASM helper processes owned by one silo.</summary>
public sealed class WasmHelperReaper : IProcessHelperReaper
{
    /// <inheritdoc/>
    public Task ReapAsync(string owner, TimeSpan timeout, CancellationToken cancellationToken = default)
        => WasmHelper.KillSiloAsync(owner, timeout, cancellationToken);
}
