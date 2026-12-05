using NinePSharp.Constants;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Kernel;

// A 9P conversation held in a C# stream, such as Dp9ik.Tls's TLS, as the mount driver's
// transport.  Fog has no devtls, so rimport binds the TLS conversation this way rather than
// through a pipe: the mount connection owns the stream for as long as the mount lives.
internal sealed class StreamPeer(Stream stream) : IResourceDataOperations
{
    public ResourceOpenHandle Handle { get; } = new(
        new ResourceHandle(new ResourceIdentity("stream", Guid.NewGuid().ToString(), 0), QidType.QTFILE),
        "stream",
        NinePConstants.ORDWR,
        0);

    public ValueTask<ResourceOpenHandle> OpenAsync(ResourceHandle resource, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle openHandle, ulong offset, uint count, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[count];
        int n = await Task.Run(() => stream.Read(buffer, 0, buffer.Length), cancellationToken);
        return buffer.AsMemory(0, n);
    }

    public async ValueTask<uint> WriteAsync(ResourceOpenHandle openHandle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken)
    {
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

    public ValueTask<ResourceStat> StatAsync(ResourceHandle resource, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public ValueTask<ResourceOpenHandle> CreateAndOpenAsync(ResourceHandle directory, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public ValueTask ClunkAsync(ResourceOpenHandle openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
        => ValueTask.CompletedTask;

    public ValueTask RemoveAsync(ResourceHandle resource, ResourceOpenHandle? openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public ValueTask<ResourceHandle?> WalkAsync(ResourceHandle directory, string name, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public ValueTask<IReadOnlyList<ResourceDirectoryEntry>> ReadDirectoryAsync(ResourceHandle directory, CancellationToken cancellationToken)
        => throw new NotSupportedException();

    public ValueTask<ResourceHandle> CreateAsync(ResourceHandle directory, string name, bool directoryEntry, CancellationToken cancellationToken)
        => throw new NotSupportedException();
}
