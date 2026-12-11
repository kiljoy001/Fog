namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The ordered bytes and hangup state of one pipe.</summary>
public sealed class PipeGroupState
{
    /// <summary>Gets the queued byte count.</summary>
    public long Length
        => throw new NotImplementedException();

    /// <summary>Gets a value indicating whether the other end has gone.</summary>
    public bool HungUp
        => throw new NotImplementedException();

    /// <summary>Writes bytes to the queue.</summary>
    public void Write(ReadOnlyMemory<byte> data)
        => throw new NotImplementedException();

    /// <summary>Reads at most the requested bytes.</summary>
    public ReadOnlyMemory<byte> Read(int count)
        => throw new NotImplementedException();

    /// <summary>Ends the pipe with end of file.</summary>
    public void Hangup()
        => throw new NotImplementedException();

    /// <summary>Reports queued bytes and hangup without reading.</summary>
    public PipeReadinessModel Readiness()
        => throw new NotImplementedException();
}
