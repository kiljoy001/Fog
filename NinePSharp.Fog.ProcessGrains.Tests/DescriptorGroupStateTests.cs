using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-023: the descriptor group is shared, copied or emptied by rfork.</summary>
public sealed class DescriptorGroupStateTests
{
    [Fact]
    public void InstallAssignsTheLowestFreeNumber()
    {
        var group = new DescriptorGroupState();

        DescriptorSlotModel first = group.Install("file:/tmp/a");
        DescriptorSlotModel second = group.Install("file:/tmp/b");

        Assert.Equal(0, first.Number);
        Assert.Equal(1, second.Number);
        Assert.Equal("file:/tmp/a", first.Handle);
    }

    [Fact]
    public void DuplicateSharesTheHandleAndOffset()
    {
        var group = new DescriptorGroupState();
        DescriptorSlotModel first = group.Install("file:/tmp/a");
        first.Offset = 7;

        int duplicate = group.Duplicate(first.Number, -1);
        DescriptorSlotModel copy = group.Get(duplicate)!;

        Assert.NotEqual(first.Number, copy.Number);
        Assert.Equal(first.Handle, copy.Handle);
        Assert.Equal(first.Offset, copy.Offset);
    }

    [Fact]
    public void CloseRemovesTheSlot()
    {
        var group = new DescriptorGroupState();
        DescriptorSlotModel slot = group.Install("file:/tmp/a");

        group.Close(slot.Number);

        Assert.Null(group.Get(slot.Number));
    }

    [Fact]
    public void ASlotThatIsNotThereIsNotRenumbered()
    {
        SyscallException error = Assert.Throws<SyscallException>(() => new DescriptorGroupState().Renumber(3, 4));

        Assert.Equal("bad file descriptor", error.Message);
    }

    [Fact]
    public void InstallRejectsANullHandle()
    {
        var group = new DescriptorGroupState();

        Assert.Throws<ArgumentNullException>(() => group.Install(null!));
    }

    [Fact]
    public void DuplicateWithTargetZeroUsesZero()
    {
        var group = new DescriptorGroupState();
        DescriptorSlotModel slot = group.Install("file:/tmp/a");

        int duplicate = group.Duplicate(slot.Number, 0);

        Assert.Equal(0, duplicate);
        Assert.Equal("file:/tmp/a", group.Get(0)!.Handle);
    }

    [Fact]
    public void DuplicateOfAClosedDescriptorThrows()
    {
        var group = new DescriptorGroupState();

        SyscallException error = Assert.Throws<SyscallException>(() => group.Duplicate(9, -1));

        Assert.Equal("bad file descriptor", error.Message);
    }

    [Fact]
    public void SnapshotReportsCloseOnExec()
    {
        var group = new DescriptorGroupState();
        group.Install("file:/tmp/a", closeOnExec: true);

        DescriptorSlotModel slot = Assert.Single(group.Snapshot());

        Assert.True(slot.CloseOnExec);
    }

    [Fact]
    public void InstallAtRejectsANegativeDescriptor()
    {
        var group = new DescriptorGroupState();

        Assert.Throws<ArgumentOutOfRangeException>(() => group.InstallAt(-1, "/tmp/a", 0, 0));
    }

    [Fact]
    public void InstallAtWithNoPathKeepsAnEmptyHandle()
    {
        var group = new DescriptorGroupState();

        group.InstallAt(3, null, 1, 7);

        DescriptorSlotModel slot = group.Get(3)!;
        Assert.Equal(string.Empty, slot.Handle);
        Assert.Null(slot.Path);
        Assert.Equal(1, slot.Mode);
        Assert.Equal(7, slot.Offset);
    }

    [Fact]
    public void InstallAtWithAPathKeepsThePathAsItsHandle()
    {
        var group = new DescriptorGroupState();

        group.InstallAt(4, "/tmp/a", 0, 0);

        Assert.Equal("/tmp/a", group.Get(4)!.Handle);
    }
}
