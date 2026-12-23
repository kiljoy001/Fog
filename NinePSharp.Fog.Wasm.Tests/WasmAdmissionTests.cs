using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class WasmAdmissionTests
{
    [Fact]
    public async Task ASecondGuestWaitsUntilTheFirstEnds()
    {
        var admission = new WasmAdmission(1);
        IDisposable first = await admission.EnterAsync();
        Task<IDisposable> second = admission.EnterAsync().AsTask();
        Assert.False(second.IsCompleted);

        first.Dispose();
        using IDisposable secondLease = await second.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task TwoGuestsMayRunWhenTheBoundAllowsIt()
    {
        var admission = new WasmAdmission(2);
        using IDisposable first = await admission.EnterAsync();
        using IDisposable second = await admission.EnterAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(1));
    }
}
