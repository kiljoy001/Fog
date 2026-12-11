using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-022 to PG-026: rfork decides which group identities the child shares.</summary>
public sealed class ProcessGroupPlannerTests
{
    private static readonly ProcessGroupIds Parent = new("ns-parent", "fd-parent", "env-parent", 100);

    public enum GroupKind
    {
        Namespace,
        Descriptor,
        Environment,
    }

    [Fact]
    public void PlanRejectsANullParent()
    {
        Assert.Throws<ArgumentNullException>(() => ProcessGroupPlanner.Plan(null!, RforkFlags.Proc, () => 1));
    }

    [Fact]
    public void PlanRejectsANullIdSource()
    {
        Assert.Throws<ArgumentNullException>(() => ProcessGroupPlanner.Plan(Parent, RforkFlags.Proc, null!));
    }

    [Fact]
    public void EachPlanGetsFreshIdentities()
    {
        const RforkFlags flags = RforkFlags.Nameg | RforkFlags.Fdg | RforkFlags.Envg | RforkFlags.Noteg;
        long next = 1000;

        ProcessGroupIds first = ProcessGroupPlanner.Plan(Parent, flags, () => ++next);
        ProcessGroupIds second = ProcessGroupPlanner.Plan(Parent, flags, () => ++next);

        Assert.NotEqual(first.NamespaceGroupId, second.NamespaceGroupId);
        Assert.NotEqual(first.DescriptorGroupId, second.DescriptorGroupId);
        Assert.NotEqual(first.EnvironmentGroupId, second.EnvironmentGroupId);
        Assert.NotEqual(first.NoteGroupId, second.NoteGroupId);
        Assert.NotEmpty(first.NamespaceGroupId);
        Assert.NotEmpty(first.DescriptorGroupId);
        Assert.NotEmpty(first.EnvironmentGroupId);
    }

    [Fact]
    public void AForkWithoutGroupFlagsSharesEveryGroup()
    {
        ProcessGroupIds child = Plan(RforkFlags.Proc);

        Assert.Equal(Parent, child);
    }

    [Fact]
    public void RFNAMEGGivesTheChildANewNamespaceGroup()
    {
        ProcessGroupIds child = Plan(RforkFlags.Nameg);

        Assert.NotEqual(Parent.NamespaceGroupId, child.NamespaceGroupId);
        Assert.Equal(Parent.DescriptorGroupId, child.DescriptorGroupId);
        Assert.Equal(Parent.EnvironmentGroupId, child.EnvironmentGroupId);
        Assert.Equal(Parent.NoteGroupId, child.NoteGroupId);
    }

    [Fact]
    public void RFFDGGivesTheChildANewDescriptorGroup()
    {
        ProcessGroupIds child = Plan(RforkFlags.Fdg);

        Assert.Equal(Parent.NamespaceGroupId, child.NamespaceGroupId);
        Assert.NotEqual(Parent.DescriptorGroupId, child.DescriptorGroupId);
        Assert.Equal(Parent.EnvironmentGroupId, child.EnvironmentGroupId);
        Assert.Equal(Parent.NoteGroupId, child.NoteGroupId);
    }

    [Fact]
    public void RFENVGGivesTheChildANewEnvironmentGroup()
    {
        ProcessGroupIds child = Plan(RforkFlags.Envg);

        Assert.Equal(Parent.NamespaceGroupId, child.NamespaceGroupId);
        Assert.Equal(Parent.DescriptorGroupId, child.DescriptorGroupId);
        Assert.NotEqual(Parent.EnvironmentGroupId, child.EnvironmentGroupId);
        Assert.Equal(Parent.NoteGroupId, child.NoteGroupId);
    }

    [Fact]
    public void RFNOTEGGivesTheChildANewNoteGroup()
    {
        ProcessGroupIds child = Plan(RforkFlags.Noteg);

        Assert.Equal(Parent.NamespaceGroupId, child.NamespaceGroupId);
        Assert.Equal(Parent.DescriptorGroupId, child.DescriptorGroupId);
        Assert.Equal(Parent.EnvironmentGroupId, child.EnvironmentGroupId);
        Assert.NotEqual(Parent.NoteGroupId, child.NoteGroupId);
    }

    [Theory]
    [InlineData(RforkFlags.Cnameg, GroupKind.Namespace)]
    [InlineData(RforkFlags.Cfdg, GroupKind.Descriptor)]
    [InlineData(RforkFlags.Cenvg, GroupKind.Environment)]
    public void ANewEmptyGroupHasItsOwnIdentity(RforkFlags flags, GroupKind kind)
    {
        ProcessGroupIds child = Plan(flags);

        Assert.NotEqual(Id(Parent, kind), Id(child, kind));
        foreach (GroupKind other in Enum.GetValues<GroupKind>().Where(other => other != kind))
        {
            Assert.Equal(Id(Parent, other), Id(child, other));
        }
    }

    private static ProcessGroupIds Plan(RforkFlags flags)
    {
        long next = 1000;
        return ProcessGroupPlanner.Plan(Parent, flags, () => ++next);
    }

    private static string Id(ProcessGroupIds groups, GroupKind kind) => kind switch
    {
        GroupKind.Namespace => groups.NamespaceGroupId,
        GroupKind.Descriptor => groups.DescriptorGroupId,
        _ => groups.EnvironmentGroupId,
    };
}
