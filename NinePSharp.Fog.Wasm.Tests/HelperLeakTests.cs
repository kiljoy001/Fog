using System.Diagnostics;
using System.Globalization;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class HelperLeakTests
{
    [Fact]
    public async Task AHelperDiesWhenItsHostDies()
    {
        string helper = Path.Combine(AppContext.BaseDirectory, "fog-wasm-helper.dll");
        using var host = Process.Start(new ProcessStartInfo("dotnet", [helper, "--host-for-test"])
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
        }) ?? throw new InvalidOperationException("host did not start");

        string? line = await host.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(line);
        int pid = int.Parse(line, CultureInfo.InvariantCulture);
        host.Kill();
        await host.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));

        bool alive = true;
        for (int i = 0; i < 50 && alive; i++)
        {
            await Task.Delay(20);
            try
            {
                alive = !Process.GetProcessById(pid).HasExited;
            }
            catch (ArgumentException)
            {
                alive = false;
            }
        }

        Assert.False(alive, $"helper {pid} outlived its host");
    }
}
