using System.Threading.Channels;

namespace NinePSharp.Fog.Dis;

// A wait file's queue of ends, one message for each read.
internal sealed class DisWait
{
    private readonly Channel<string> ends = Channel.CreateUnbounded<string>();

    public void Post(string message) => ends.Writer.TryWrite(message);

    public void Close() => ends.Writer.TryComplete();

    // The next end, or null once the queue is closed and empty.
    public async ValueTask<string?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await ends.Reader.ReadAsync(cancellationToken);
        }
        catch (ChannelClosedException)
        {
            return null;
        }
    }
}
