using NinePSharp.Constants;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

public sealed class KernelFileStatsTests
{
    [Theory]
    [InlineData(60, 60)]
    [InlineData(59, 2)]
    public void AStatRecordComesWholeOnlyWhenTheBufferHoldsIt(uint count, int length)
        => Assert.Equal(length, KernelFileStats.Bound(new byte[60], count).Length);

    [Theory]
    [InlineData("srv", 's', 0u)]
    [InlineData("#c", 'c', 0u)]
    [InlineData("#c7", 'c', 7u)]
    [InlineData("#c12", 'c', 12u)]
    public void ADeviceSplitsItsLetterAndNumber(string device, char type, uint number)
        => Assert.Equal((type, number), KernelFileStats.Device(new ResourceHandle(new ResourceIdentity("p", device, 0), QidType.QTFILE)));
}
