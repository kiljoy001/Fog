using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Storage;

// A file server that can promise a descriptor's writes survive a restart. Fog asks for it by type;
// a server without it refuses a WASI sync as unsupported rather than pretending.
public interface IDurableStore
{
    // Commits everything written through the descriptor, as fd_sync and fd_datasync ask.
    ValueTask SyncAsync(ResourceOpenHandle handle, ResourceOperationContext context, CancellationToken cancellationToken);
}
