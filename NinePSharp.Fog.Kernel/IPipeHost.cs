using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Kernel;

/// <summary>Creates and services a pipe that a pipe group grain owns.</summary>
public interface IPipeHost
{
    /// <summary>Gets the resource provider name of the pipe's descriptors.</summary>
    string Provider { get; }

    /// <summary>Gets the operations for the pipe's descriptors.</summary>
    IResourceDataOperations Operations { get; }

    /// <summary>Creates one pipe and returns its read and write handles.</summary>
    ValueTask<(ResourceOpenHandle Read, ResourceOpenHandle Write)> CreateAsync(CancellationToken cancellationToken);

    /// <summary>Creates the read end of a pipe that has no writer.</summary>
    ValueTask<ResourceOpenHandle> CreateReaderAsync(CancellationToken cancellationToken);

    /// <summary>Closes one end of a pipe.</summary>
    ValueTask CloseAsync(ResourceOpenHandle handle, CancellationToken cancellationToken);
}
