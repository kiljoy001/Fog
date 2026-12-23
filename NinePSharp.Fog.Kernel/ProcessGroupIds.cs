namespace NinePSharp.Fog.Kernel;

/// <summary>The group identities a process shares with its children.</summary>
/// <param name="NamespaceGroupId">The namespace group's identity.</param>
/// <param name="DescriptorGroupId">The descriptor group's identity.</param>
/// <param name="EnvironmentGroupId">The environment group's identity.</param>
/// <param name="NoteGroupId">The note group's identity.</param>
public sealed record ProcessGroupIds(
    string NamespaceGroupId,
    string DescriptorGroupId,
    string EnvironmentGroupId,
    long NoteGroupId);
