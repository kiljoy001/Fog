using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>Decides which group identities a child joins at the rfork boundary.</summary>
public static class ProcessGroupPlanner
{
    /// <summary>
    /// Returns the child's groups. A group whose own flag is set is newly allocated; a group whose
    /// copy/empty flag is set is newly allocated and starts empty; every other group is shared with
    /// the parent.
    /// </summary>
    public static ProcessGroupIds Plan(ProcessGroupIds parent, RforkFlags flags, Func<long> nextId)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(nextId);
        string namespaces = (flags & (RforkFlags.Nameg | RforkFlags.Cnameg)) != 0
            ? $"ns-{nextId()}"
            : parent.NamespaceGroupId;
        string descriptors = (flags & (RforkFlags.Fdg | RforkFlags.Cfdg)) != 0
            ? $"fd-{nextId()}"
            : parent.DescriptorGroupId;
        string environments = (flags & (RforkFlags.Envg | RforkFlags.Cenvg)) != 0
            ? $"env-{nextId()}"
            : parent.EnvironmentGroupId;
        long notes = (flags & RforkFlags.Noteg) != 0 ? nextId() : parent.NoteGroupId;
        return new ProcessGroupIds(namespaces, descriptors, environments, notes);
    }
}
