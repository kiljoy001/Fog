namespace NinePSharp.Fog.Kernel;

// The mount connection's hold on a stream, as the lease on a descriptor's channel; closing
// the last mount over it closes the stream, as the last mount of /fd/0 closes the caller's.
// A stream over a descriptor is read and written by the holder process, which stays until
// the mount lets go, so the caller may exit after mounting.
internal sealed class StreamLease(Stream stream, Process? holder = null) : IAsyncDisposable
{
    public ValueTask DisposeAsync()
    {
        holder?.Kill();
        stream.Dispose();
        return ValueTask.CompletedTask;
    }
}
