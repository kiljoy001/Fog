using NinePSharp.Fog.Wasm;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class Preview1ModuleTests
{
    // A memory section's flags, for a module whose one memory is shared (2) or not (0). The
    // section is id 5, a length, the memory count and the flags.
    [Fact]
    public void ASharedMemorySectionAtTheEndIsRead()
        => Assert.True(Preview1Module.SharesMemory(Image(5, 3, 1, 2, 0)));

    [Fact]
    public void AnUnsharedMemorySectionIsRead()
        => Assert.False(Preview1Module.SharesMemory(Image(5, 3, 1, 0, 0)));

    [Fact]
    public void ALastSectionThatIsNotMemoryIsRefused()
        => Assert.False(Preview1Module.SharesMemory(Image(1, 0)));

    [Fact]
    public void ALengthWithNoEndIsRefused()
        => Assert.False(Preview1Module.SharesMemory(Image(5, 0x80, 0x80, 0x80, 0x80, 0x80, 1, 2)));

    [Fact]
    public void AMemorySectionWithoutFlagsIsRefused()
        => Assert.False(Preview1Module.SharesMemory(Image(5, 1, 1)));

    [Fact]
    public void ASectionLongerThanTheImageIsRefused()
        => Assert.False(Preview1Module.SharesMemory(Image(5, 12, 1, 2)));

    [Fact]
    public void APlausibleImageHasSectionsThatFit()
        => Assert.False(Preview1Module.Plausible(Image(2, 12, 0)));

    [Fact]
    public void ATruncatedSectionLengthIsNotPlausible()
        => Assert.False(Preview1Module.Plausible(Image(2, 0x80, 0x80, 0x80, 0x80, 0x80)));

    [Fact]
    public void AnInvalidTypeSectionIsNotPlausible()
        => Assert.False(Preview1Module.Plausible(Image(1, 1, 0xff)));

    [Fact]
    public void AnEmptyTypeSectionIsValid()
        => Assert.True(Preview1Module.ValidTypes(Image(0), 8, 9));

    [Fact]
    public void ATruncatedTypeCountIsRefused()
        => Assert.False(Preview1Module.ValidTypes(Image(0x80, 0x80, 0x80, 0x80, 0x80), 8, 13));

    [Fact]
    public void OneFunctionTypeIsValid()
        => Assert.True(Preview1Module.ValidTypes(Image(1, 0x60, 0, 0), 8, 12));

    [Fact]
    public void AnotherTypeFormIsRefused()
        => Assert.False(Preview1Module.ValidTypes(Image(1, 0x61, 0, 0), 8, 12));

    [Fact]
    public void ATypeWithAnOverlongResultsVectorIsRefused()
        => Assert.False(Preview1Module.ValidTypes(Image(1, 0x60, 0, 0xff), 8, 13));

    [Fact]
    public void AnEmptyVectorIsValid()
    {
        int at = 8;
        Assert.True(Preview1Module.ValidVector(Image(0), ref at, 9));
    }

    [Fact]
    public void ATruncatedVectorCountIsRefused()
    {
        int at = 8;
        Assert.False(Preview1Module.ValidVector(Image(0x80, 0x80, 0x80, 0x80, 0x80), ref at, 13));
    }

    [Fact]
    public void AVectorLongerThanTheSectionIsRefused()
    {
        int at = 8;
        Assert.False(Preview1Module.ValidVector(Image(12, 0), ref at, 9));
    }

    [Fact]
    public void OneVectorElementIsValid()
    {
        int at = 8;
        Assert.True(Preview1Module.ValidVector(Image(1, 0x7f), ref at, 10));
    }

    [Fact]
    public void AnEmptyCodeSectionIsValid()
        => Assert.True(Preview1Module.ValidCode(Image(0), 8, 9));

    [Fact]
    public void ATruncatedCodeCountIsRefused()
        => Assert.False(Preview1Module.ValidCode(Image(0x80, 0x80, 0x80, 0x80, 0x80), 8, 13));

    [Fact]
    public void ATruncatedCodeSizeIsRefused()
        => Assert.False(Preview1Module.ValidCode(Image(1, 0x80, 0x80, 0x80, 0x80, 0x80), 8, 14));

    [Fact]
    public void ACodeEntryLongerThanTheSectionIsRefused()
        => Assert.False(Preview1Module.ValidCode(Image(1, 12, 0), 8, 11));

    [Fact]
    public void OneCodeEntryIsValid()
        => Assert.True(Preview1Module.ValidCode(Image(1, 1, 0), 8, 11));

    [Fact]
    public void ACodeEntryWithMoreLocalsThanItsBodyIsRefused()
        => Assert.False(Preview1Module.ValidCode(Image(1, 2, 2, 0), 8, 12));

    private static byte[] Image(params byte[] body)
        => [0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00, .. body];
}
