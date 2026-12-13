namespace NinePSharp.Fog.ProcessGrains;

/// <summary>The ordered bytes and hangup state of one pipe.</summary>
public sealed class PipeGroupState
{
    private readonly Queue<byte> bytes = new();
    private bool hungUp;

    /// <summary>Gets the queued byte count.</summary>
    public long Length => bytes.Count;

    /// <summary>Gets a value indicating whether the other end has gone.</summary>
    public bool HungUp => hungUp;

    /// <summary>Writes bytes to the queue.</summary>
    public void Write(ReadOnlyMemory<byte> data)
    {
        if (hungUp)
        {
            throw new IOException("i/o on hungup channel");
        }

        foreach (byte value in data.Span)
        {
            bytes.Enqueue(value);
        }
    }

    /// <summary>Reads at most the requested bytes.</summary>
    public ReadOnlyMemory<byte> Read(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        int length = Math.Min(count, bytes.Count);
        var result = new byte[length];
        for (int i = 0; i < length; i++)
        {
            result[i] = bytes.Dequeue();
        }

        return result;
    }

    /// <summary>Ends the pipe with end of file.</summary>
    public void Hangup() => hungUp = true;

    /// <summary>Reports queued bytes and hangup without reading.</summary>
    public PipeReadinessModel Readiness() => new() { Queued = bytes.Count, HungUp = hungUp };
}
