using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans activation wrapper over <see cref="FogProcess"/>.</summary>
public sealed class FogProcessGrain : Grain, IFogProcessGrain
{
    /// <inheritdoc/>
    public Task<FogProcessState> SpawnAsync(FogProcessSpawnModel request)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<FogProcessState> ExecAsync(string path, string[] argv)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<FogWaitmsgModel> WaitAsync()
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<FogWaitmsgModel> KillAsync(string note)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task PostNoteAsync(string note)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<FogProcessState> GetStateAsync()
        => throw new NotImplementedException();
}
