using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over <see cref="PipeGroupState"/>.</summary>
public sealed class PipeGrain : Grain, IPipeGrain
{
    /// <inheritdoc/>
    public Task WriteAsync(byte[] data)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<byte[]> ReadAsync(int count)
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task HangupAsync()
        => throw new NotImplementedException();

    /// <inheritdoc/>
    public Task<PipeReadinessModel> ReadinessAsync()
        => throw new NotImplementedException();
}
