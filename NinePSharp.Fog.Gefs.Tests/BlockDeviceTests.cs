using NinePSharp.Fog.Storage;
using Xunit;

namespace NinePSharp.Fog.Gefs.Tests;

public sealed class BlockDeviceTests
{
    [Fact]
    public async Task ABlockSurvivesASyncAndReopenThroughTheUniversalDevice()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fog-block-{Guid.NewGuid():N}");
        byte[] written = Enumerable.Range(0, 4096).Select(value => (byte)value).ToArray();
        try
        {
            await using (FileBlockDevice device = FileBlockDevice.Create(path, 4, 4096))
            {
                await device.WriteAsync(2, written, CancellationToken.None);
                await device.SyncAsync(CancellationToken.None);
            }

            await using (FileBlockDevice device = FileBlockDevice.Open(path, 4096))
            {
                var read = new byte[4096];
                await device.ReadAsync(2, read, CancellationToken.None);
                Assert.Equal(written, read);
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ANewDeviceIsItsOwnersAloneAndTakesOnlyTheBlocksWritten()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fog-block-{Guid.NewGuid():N}");
        try
        {
            await using (FileBlockDevice device = FileBlockDevice.Create(path, 16384, 16384))
            {
                await device.WriteAsync(3, new byte[16384], CancellationToken.None);
                Assert.Throws<IOException>(() => File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite).Dispose());
            }

            Assert.Equal(16384L * 16384, new FileInfo(path).Length);
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ABadBlockSizeIsRefusedOnOpen()
    {
        string path = Path.Combine(Path.GetTempPath(), $"fog-block-{Guid.NewGuid():N}");
        try
        {
            await File.WriteAllBytesAsync(path, new byte[1000]);
            Assert.Throws<IOException>(() => FileBlockDevice.Open(path, 4096));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
