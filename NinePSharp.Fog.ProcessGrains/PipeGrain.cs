using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The Orleans wrapper over <see cref="PipeGroupState"/>.</summary>
public sealed class PipeGrain : Grain, IPipeGrain
{
    private readonly PipeGroupState group = new();

    /// <inheritdoc/>
    public Task WriteAsync(byte[] data)
    {
        group.Write(data);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<byte[]> ReadAsync(int count)
        => Task.FromResult(group.Read(count).ToArray());

    /// <inheritdoc/>
    public Task HangupAsync()
    {
        group.Hangup();
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<PipeReadinessModel> ReadinessAsync()
        => Task.FromResult(group.Readiness());
}
