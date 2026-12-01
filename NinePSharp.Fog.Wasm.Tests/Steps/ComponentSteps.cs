using NinePSharp.Constants;
using NinePSharp.Fog.Wasm.Tests.Support;
using Reqnroll;

namespace NinePSharp.Fog.Wasm.Tests.Steps;

[Binding]
public sealed class ComponentSteps(WasmDriver driver)
{
    [Given(@"^""(.*)"" holds the component ""(.*)""$")]
    public async Task GivenComponent(string path, string fixture)
        => await WriteAsync(path, ComponentFixture.WithCore(await CoreAsync(fixture)));

    [Given(@"^""(.*)"" holds the linked component ""(.*)"" and ""(.*)""$")]
    public async Task GivenLinkedComponent(string path, string first, string second)
        => await WriteAsync(path, ComponentFixture.WithCores([await CoreAsync(first), await CoreAsync(second)]));

    private static Task<byte[]> CoreAsync(string fixture)
        => File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture + ".wasm"));

    private async Task WriteAsync(string path, byte[] component)
    {
        int fd = await driver.Init.CreateAsync(path, NinePConstants.OWRITE, 0b111_111_101);
        await driver.Init.WriteAsync(fd, component);
        await driver.Init.CloseAsync(fd);
    }
}
