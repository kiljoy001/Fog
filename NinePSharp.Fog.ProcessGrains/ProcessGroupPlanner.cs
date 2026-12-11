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
        => throw new NotImplementedException();
}
