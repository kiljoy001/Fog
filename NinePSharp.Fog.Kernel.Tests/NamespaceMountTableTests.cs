using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

/// <summary>
/// The kernel's namespace rule: one mount table, and #d and #e are devices mounted into it.
/// </summary>
public sealed class NamespaceMountTableTests
{
    [Fact]
    public async Task ADupDeviceBoundInTheTableListsTheProcessDescriptors()
    {
        Process init = await BootAsync();
        await init.BindAsync("#d", "/n", MountFlags.Replace);

        int listing = await init.OpenAsync("/n", NinePConstants.OREAD);
        IReadOnlyList<Stat> entries = await init.DirReadAsync(listing);

        Assert.Contains(entries, entry => entry.Name == listing.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await init.CloseAsync(listing);
    }

    [Fact]
    public async Task AnEnvironmentDeviceBoundInTheTableIsTheSameEnvironment()
    {
        Process init = await BootAsync();
        await init.BindAsync("#e", "/n", MountFlags.Replace | MountFlags.Create);

        int write = await init.CreateAsync("/n/hello", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(write, "world"u8.ToArray());
        await init.CloseAsync(write);
        int read = await init.OpenAsync("/n/hello", NinePConstants.OREAD);
        ReadOnlyMemory<byte> value = await init.ReadAsync(read, 5);

        Assert.Equal("world", System.Text.Encoding.UTF8.GetString(value.Span));
        await init.CloseAsync(read);
    }

    private static async Task<Process> BootAsync()
    {
        var files = new RamFs("ram", "#R", "glenda");
        var kernel = new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root, "glenda");
        return await kernel.BootAsync();
    }
}
