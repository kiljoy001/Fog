using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The durable queue of one pipe, named by both ends' descriptors.</summary>
public interface IPipeGrain : IGrainWithStringKey
{
    /// <summary>Writes bytes to the queue.</summary>
    Task WriteAsync(byte[] data);

    /// <summary>Reads at most the requested bytes.</summary>
    Task<byte[]> ReadAsync(int count);

    /// <summary>Ends the pipe with end of file.</summary>
    Task HangupAsync();

    /// <summary>Reports queued bytes and hangup without reading.</summary>
    Task<PipeReadinessModel> ReadinessAsync();
}
