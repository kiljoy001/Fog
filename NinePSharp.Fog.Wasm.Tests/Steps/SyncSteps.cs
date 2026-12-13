using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Gefs;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using NinePSharp.Fog.Wasm.Tests.Support;
using NinePSharp.Namespaces;
using Reqnroll;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests.Steps;

// A kernel whose files are a gefs store in a temporary file, so the store can be closed and opened
// again after a sync; the store's own writes are then read without the kernel.
[Binding]
public sealed class SyncSteps(WasmDriver driver)
{
    private GefsServer? server;
    private GefsFs? files;
    private string? path;

    [Given("a kernel on a gefs store that runs WASM applications")]
    public async Task GivenGefsKernel()
    {
        path = Path.Combine(Path.GetTempPath(), $"fog-wasm-sync-{Guid.NewGuid():N}");
        server = GefsServer.Create(path, 1024, 1, "adm", (user, group) => user == group, driver.Clock);
        files = server.Attach("main", "adm");
        driver.Init = await new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root, "adm", new WasmLoader(driver.Clock).LoadAsync).BootAsync();
    }

    [When("the store is closed and opened again")]
    public void WhenReopened()
    {
        server!.Dispose();
        server = GefsServer.Open(path!, (user, group) => user == group, driver.Clock);
        files = server.Attach("main", "adm");
    }

    [Then(@"^the reopened store's ""(.*)"" holds ""(.*)""$")]
    public async Task ThenHolds(string name, string contents)
    {
        string[] elements = name.Trim('/').Split('/');
        ResourceHandle directory = files!.Root;
        for (int i = 0; i < elements.Length - 1; i++)
        {
            directory = await files.WalkAsync(directory, elements[i], CancellationToken.None) ?? throw new Xunit.Sdk.XunitException($"{name} is missing");
        }

        ResourceHandle file = await files.WalkAsync(directory, elements[^1], CancellationToken.None) ?? throw new Xunit.Sdk.XunitException($"{name} is missing");
        var context = new ResourceOperationContext(new ResourceOperationId("sync", 1), 0, "adm");
        ResourceOpenHandle open = await files.OpenAsync(file, NinePConstants.OREAD, context, CancellationToken.None);
        try
        {
            Assert.Equal(contents, Encoding.UTF8.GetString((await files.ReadAsync(open, 0, 64, CancellationToken.None)).Span));
        }
        finally
        {
            await files.ClunkAsync(open, context, CancellationToken.None);
        }
    }

    [AfterScenario]
    public void AfterScenario()
    {
        server?.Dispose();
        server = null;
        if (path is not null && File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
