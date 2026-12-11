using System.Collections.Concurrent;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Namespaces.Orleans;
using Orleans;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>A small writable resource grain at /tmp: files are created, written and removed.</summary>
public sealed class TestWorkspaceGrain : Grain, ITestWorkspaceGrain
{
    /// <summary>The resource provider name.</summary>
    internal const string Provider = "workspace";

    private const ulong RootPath = 1;
    private readonly ConcurrentDictionary<ulong, (string Name, byte[] Data)> files = new();
    private ulong nextPath = RootPath;
    private int nextHandle;

    /// <inheritdoc/>
    public Task<ResourceHandleModel?> GetParentAsync(ResourceHandleModel resource)
        => Task.FromResult(resource.Identity.Path == RootPath ? null : Root());

    /// <inheritdoc/>
    public Task<ResourceHandleModel?> WalkAsync(ResourceHandleModel directory, string name)
    {
        KeyValuePair<ulong, (string Name, byte[] Data)> match = files.FirstOrDefault(pair => pair.Value.Name == name);
        return Task.FromResult(directory.Identity.Path == RootPath && match.Value.Name is not null ? File(match.Key) : null);
    }

    /// <inheritdoc/>
    public Task<ResourceDirectoryEntryModel[]> ReadDirectoryAsync(ResourceHandleModel directory)
        => Task.FromResult(files.OrderBy(pair => pair.Value.Name, StringComparer.Ordinal)
            .Select(pair => new ResourceDirectoryEntryModel(pair.Value.Name, File(pair.Key)))
            .ToArray());

    /// <inheritdoc/>
    public Task<ResourceHandleModel> CreateAsync(ResourceHandleModel directory, string name, bool directoryEntry)
    {
        if (directory.Identity.Path != RootPath || directoryEntry)
        {
            throw new ResourceCreateRejectedGrainException("permission denied");
        }

        ulong path = ++nextPath;
        files[path] = (name, []);
        return Task.FromResult(File(path));
    }

    /// <inheritdoc/>
    public Task<ResourceOpenHandleModel> OpenAsync(ResourceHandleModel resource, byte mode, ResourceOperationContextModel context)
    {
        if ((mode & NinePConstants.OTRUNC) != 0 && files.TryGetValue(resource.Identity.Path, out (string Name, byte[] Data) value))
        {
            files[resource.Identity.Path] = (value.Name, []);
        }

        return Task.FromResult(new ResourceOpenHandleModel(resource, $"open-{Interlocked.Increment(ref nextHandle)}", mode, 8192));
    }

    /// <inheritdoc/>
    public Task<byte[]> ReadAsync(ResourceOpenHandleModel openHandle, ulong offset, uint count)
    {
        if (!files.TryGetValue(openHandle.Resource.Identity.Path, out (string Name, byte[] Data) value))
        {
            return Task.FromResult(Array.Empty<byte>());
        }

        int start = (int)Math.Min(offset, (ulong)value.Data.Length);
        return Task.FromResult(value.Data.AsSpan(start, (int)Math.Min(count, (uint)(value.Data.Length - start))).ToArray());
    }

    /// <inheritdoc/>
    public Task<uint> WriteAsync(ResourceOpenHandleModel openHandle, ulong offset, byte[] data, ResourceOperationContextModel context)
    {
        (string name, byte[] existing) = files[openHandle.Resource.Identity.Path];
        byte[] updated = existing.Length >= (int)offset + data.Length ? existing.ToArray() : new byte[(int)offset + data.Length];
        existing.AsSpan(0, Math.Min(existing.Length, updated.Length)).CopyTo(updated);
        data.CopyTo(updated, (int)offset);
        files[openHandle.Resource.Identity.Path] = (name, updated);
        return Task.FromResult((uint)data.Length);
    }

    /// <inheritdoc/>
    public Task<ResourceStatModel> StatAsync(ResourceHandleModel resource)
    {
        bool root = resource.Identity.Path == RootPath;
        uint mode = root ? (uint)NinePConstants.FileMode9P.DMDIR | 0x1FF : 0x1B6;
        string name = root ? "/" : files[resource.Identity.Path].Name;
        ulong length = root ? 0 : (ulong)files[resource.Identity.Path].Data.Length;
        return Task.FromResult(new ResourceStatModel(resource, name, mode, 0, 0, length, "glenda", "glenda", "glenda"));
    }

    /// <inheritdoc/>
    public Task<ResourceOpenHandleModel> CreateAndOpenAsync(
        ResourceHandleModel directory,
        string name,
        uint permissions,
        byte mode,
        ResourceOperationContextModel context)
    {
        if (directory.Identity.Path != RootPath)
        {
            throw new ResourceCreateRejectedGrainException("permission denied");
        }

        ulong path = ++nextPath;
        files[path] = (name, []);
        return Task.FromResult(new ResourceOpenHandleModel(File(path), $"open-{Interlocked.Increment(ref nextHandle)}", mode, 8192));
    }

    /// <inheritdoc/>
    public Task ClunkAsync(ResourceOpenHandleModel openHandle, ResourceOperationContextModel context)
    {
        if ((openHandle.Mode & NinePConstants.ORCLOSE) != 0)
        {
            files.TryRemove(openHandle.Resource.Identity.Path, out _);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task RemoveAsync(ResourceHandleModel resource, ResourceOpenHandleModel? openHandle, ResourceOperationContextModel context)
    {
        files.TryRemove(resource.Identity.Path, out _);
        return Task.CompletedTask;
    }

    private ResourceHandleModel Root()
        => new(new ResourceIdentityModel(Provider, this.GetPrimaryKeyString(), RootPath), QidType.QTDIR, 0);

    private ResourceHandleModel File(ulong path)
        => new(new ResourceIdentityModel(Provider, this.GetPrimaryKeyString(), path), QidType.QTFILE, 0);
}
