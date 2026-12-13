using System.Collections.Concurrent;
using NinePSharp.Constants;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Kernel;

// A C# stream as a file descriptor, so srv can post it in /srv and mount can mount it, as
// 9front's tlsclient leaves its TLS conversation on fd 0.  The stream belongs to the mount
// connection once mounted; the device holds it until the last descriptor is closed.
internal sealed class StreamDevice : IResourceDataOperations
{
    public const string Provider = "stream";

    private readonly ConcurrentDictionary<string, Stream> streams = new(StringComparer.Ordinal);
    private long next;

    public ResourceOpenHandle Install(Stream stream)
    {
        string id = Interlocked.Increment(ref next).ToString(System.Globalization.CultureInfo.InvariantCulture);
        streams[id] = stream;
        return new ResourceOpenHandle(
            new ResourceHandle(new ResourceIdentity(Provider, id, 0), QidType.QTFILE),
            id,
            NinePConstants.ORDWR,
            0);
    }

    public ValueTask<ResourceOpenHandle> OpenAsync(ResourceHandle resource, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => ValueTask.FromResult(new ResourceOpenHandle(resource, resource.Identity.Device, mode, 0));

    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle openHandle, ulong offset, uint count, CancellationToken cancellationToken)
    {
        Stream stream = StreamOf(openHandle);
        byte[] buffer = new byte[count];
        int n = await Task.Run(() => stream.Read(buffer, 0, buffer.Length), cancellationToken);
        return buffer.AsMemory(0, n);
    }

    public async ValueTask<uint> WriteAsync(ResourceOpenHandle openHandle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken)
    {
        Stream stream = StreamOf(openHandle);
        byte[] bytes = data.ToArray();
        await Task.Run(
            () =>
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            },
            cancellationToken);
        return (uint)bytes.Length;
    }

    public ValueTask ClunkAsync(ResourceOpenHandle openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
    {
        if (streams.TryRemove(openHandle.HandleId, out Stream? stream))
        {
            stream.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<ResourceStat> StatAsync(ResourceHandle resource, CancellationToken cancellationToken)
        => ValueTask.FromResult(new ResourceStat(resource, resource.Identity.Device, 0b110_110_110, 0, 0, 0, "none", "none", "none"));

    public ValueTask<ResourceOpenHandle> CreateAndOpenAsync(ResourceHandle directory, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public ValueTask RemoveAsync(ResourceHandle resource, ResourceOpenHandle? openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public ValueTask<ResourceHandle?> WalkAsync(ResourceHandle directory, string name, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public ValueTask<IReadOnlyList<ResourceDirectoryEntry>> ReadDirectoryAsync(ResourceHandle directory, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public ValueTask<ResourceHandle> CreateAsync(ResourceHandle directory, string name, bool directoryEntry, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    private Stream StreamOf(ResourceOpenHandle handle)
        => streams.TryGetValue(handle.HandleId, out Stream? stream) ? stream : throw new IOException(Errors.BadFd);
}
