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

        // Stryker disable once NullCoalescing : FactoryChildSharesTheParentsNamespaceBindThroughItsGroup shows the child namespace comes from the shared group; processGroup is selected from groups.NamespaceGroupId below and Process.Bind builds its plane from process.ProcessGroup.MountTable (Process.cs:1557), while both root forms attach RootDevice.Root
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
        // Stryker disable once Equality,Block : VProcessTable.ReserveId starts at 1 and no process 0 exists (FactoryRootChildHasNoParentIdOrParentProcess asserts Table.Get(0) throws KeyNotFoundException), so the fallback also returns null
        if (parentPid <= 0)
        {
            return null;
        }

        try
        {
            return kernel.Table.Get(parentPid);
        }

        // Stryker disable once Block : removing the catch body's return leaves FindParent with no return path (CS0161), which does not compile
        catch (KeyNotFoundException)
        {
            return null;
        }
    }
}
