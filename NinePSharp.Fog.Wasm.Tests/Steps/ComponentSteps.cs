using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm.Tests.Support;
using NinePSharp.Messages;
using Reqnroll;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests.Steps;

[Binding]
public sealed class ComponentSteps(WasmDriver driver)
{
    private string error = string.Empty;
    private Waitmsg? waited;

    [When(@"^a child with pipes as descriptors 1 and 2 execs ""(.*)""$")]
    public async Task WhenStdoutAndStderr(string path)
    {
        var (stdout, fromOut) = await driver.Init.PipeAsync();
        var (stderr, fromErr) = await driver.Init.PipeAsync();
        driver.Init.Fork(RforkFlags.Fdg, async process =>
        {
            await process.DupAsync(stdout, 1);
            await process.DupAsync(stderr, 2);
            await process.CloseAsync(fromOut);
            await process.CloseAsync(fromErr);
            await process.CloseAsync(stdout);
            await process.CloseAsync(stderr);
            await process.ExecAsync(path, [path]);
        });
        await driver.Init.CloseAsync(stdout);
        await driver.Init.CloseAsync(stderr);
        Task<Waitmsg> wait = driver.Init.WaitAsync().WaitAsync(WasmDriver.Bound);
        var text = new StringBuilder();
        for (ReadOnlyMemory<byte> block; !(block = await driver.Init.ReadAsync(fromErr, 64).AsTask().WaitAsync(WasmDriver.Bound)).IsEmpty;)
        {
            text.Append(Encoding.UTF8.GetString(block.Span));
        }

        error = text.ToString();
        waited = await wait;
    }

    [Then(@"^the stderr pipe holds ""(.*)""$")]
    public void ThenStderr(string text) => Assert.Equal(text, error);

    [Then("the component's wait message is empty")]
    public void ThenEmpty() => Assert.Equal(string.Empty, waited!.Message);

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
