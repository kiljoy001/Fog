using NinePSharp.Fog.Gefs;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Host;

// gefs -f on a file in the namespace: the device a descriptor of the process serving the store
// names, read and written at offsets, one call at a time, as the store's procs share one fd. A
// call the process can no longer make, as it has been killed, fails as a broken device's would,
// and says so once to whoever serves the store.
internal sealed class KernelDevice(Process process, int fd, long size) : Device
{
    private readonly object gate = new();

    private Action? gone;

    // Called once, when the process is found gone.
    public Action? Gone
    {
        set => gone = value;
    }

    public override long Size => size;

    public override void Read(long offset, Span<byte> block)
    {
        lock (gate)
        {
            while (!block.IsEmpty)
            {
                ReadOnlyMemory<byte> got = Wait(process.PReadAsync(fd, block.Length, offset));
                if (got.IsEmpty)
                {
                    throw new GefsException("i/o error");
                }

                got.Span.CopyTo(block);
                block = block[got.Length..];
                offset += got.Length;
            }
        }
    }

    public override void Write(long offset, ReadOnlySpan<byte> block)
    {
        byte[] data = block.ToArray();
        lock (gate)
        {
            for (int done = 0; done < data.Length;)
            {
                int n = Wait(process.PWriteAsync(fd, data.AsMemory(done), offset + done));
                if (n <= 0)
                {
                    throw new GefsException("i/o error");
                }

                done += n;
            }
        }
    }

    // A wstat that changes nothing, which a file server takes as a request to sync.
    public override void Flush()
    {
        lock (gate)
        {
            Wait(process.FWStatAsync(fd, Process.NullDir));
        }
    }

    private static async ValueTask<bool> Unit(ValueTask call)
    {
        await call;
        return true;
    }

    private T Wait<T>(ValueTask<T> call)
    {
        try
        {
            return call.AsTask().GetAwaiter().GetResult();
        }
        catch (SyscallException error)
        {
            throw new GefsException(error.Message);
        }
        catch (Exception error)
        {
            Interlocked.Exchange(ref gone, null)?.Invoke();
            throw new GefsException($"i/o error: {error.Message}");
        }
    }

    private void Wait(ValueTask call) => Wait(Unit(call));
}
