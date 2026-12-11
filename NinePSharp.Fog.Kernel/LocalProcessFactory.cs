using System.Collections.Concurrent;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Kernel;

/// <summary>The in-process factory, used when the kernel is not hosted in a grain.</summary>
public sealed class LocalProcessFactory : IProcessFactory
{
    private readonly ConcurrentDictionary<string, VProcessGroup> namespaces = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DescriptorGroup> descriptors = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RamFs> environments = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public Process Create(FogKernel kernel, long pid, long parentPid, ProcessGroupIds groups, string user, string text)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(groups);
        VProcess? parent = FindParent(kernel, parentPid);
        NamespaceChannel root = parent?.Root.Clone()
            ?? new NamespaceNavigator(new MountTable(), kernel.Files).Attach(RootDevice.Root);
        NamespaceChannel dot = parent?.CurrentDirectory.Clone() ?? root.Clone();
        VProcessGroup processGroup = namespaces.GetOrAdd(
            groups.NamespaceGroupId,
            _ => new VProcessGroup(kernel.Table.ReserveId(), new MountTable()));
        DescriptorGroup descriptorGroup = descriptors.GetOrAdd(
            groups.DescriptorGroupId,
            _ => new DescriptorGroup());
        RamFs environment = environments.GetOrAdd(
            groups.EnvironmentGroupId,
            _ => kernel.NewEnvironment());
        var vprocess = new VProcess(pid, parentPid > 0 ? parentPid : null, processGroup, root, dot, descriptorGroup);
        Process? parentProcess = parentPid > 0 ? kernel.Processes.GetValueOrDefault(parentPid) : null;
        return new Process(kernel, vprocess, parentProcess, environment, text, user, groups.NoteGroupId);
    }

    private static VProcess? FindParent(FogKernel kernel, long parentPid)
    {
        if (parentPid <= 0)
        {
            return null;
        }

        try
        {
            return kernel.Table.Get(parentPid);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }
}
