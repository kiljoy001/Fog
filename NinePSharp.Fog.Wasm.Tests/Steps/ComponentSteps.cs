using NinePSharp.Constants;
using NinePSharp.Fog.Wasm.Tests.Support;
using Reqnroll;

namespace NinePSharp.Fog.Wasm.Tests.Steps;

[Binding]
public sealed class ComponentSteps(WasmDriver driver)
{
    [Given(@"^""(.*)"" holds the component ""(.*)""$")]
    public async Task GivenComponent(string path, string fixture)
    {
        byte[] core = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture + ".wasm"));
        byte[] component = ComponentFixture.WithCore(core);
        int fd = await driver.Init.CreateAsync(path, NinePConstants.OWRITE, 0b111_111_101);
        await driver.Init.WriteAsync(fd, component);
        await driver.Init.CloseAsync(fd);
    }
}
