using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Server;
using Xunit;

namespace NinePSharp.Fog.Server.Tests;

public sealed class LocalDriveTests
{
    private const string Root = "/bin/base/vps";
    private const string Drive = Root + "/" + LocalDrive.RelativePath;

    [Fact]
    public async Task AWriteIsVisibleToAReadBeforeClose()
    {
        Process process = await BootWithDriveAsync();
        int writer = await process.CreateAsync(Drive + "/a", NinePConstants.OWRITE, 0b110_100_100);
        try
        {
            await process.PWriteAsync(writer, "abcdef"u8.ToArray(), 0);
            int reader = await process.OpenAsync(Drive + "/a", NinePConstants.OREAD);
            try
            {
                Assert.Equal("abcdef", Encoding.UTF8.GetString((await process.PReadAsync(reader, 6, 0)).Span));
            }
            finally
            {
                await process.CloseAsync(reader);
            }
        }
        finally
        {
            await process.CloseAsync(writer);
        }
    }

    [Fact]
    public async Task ARangeReadReadsOnlyThatRange()
    {
        Process process = await BootWithDriveAsync();
        await WriteAsync(process, Drive + "/big", "0123456789abcdef");
        Assert.Equal("4567", await ReadTextAsync(process, Drive + "/big", 4, 4));
        Assert.Equal("cdef", await ReadTextAsync(process, Drive + "/big", 12, 4));
        Assert.Equal(string.Empty, await ReadTextAsync(process, Drive + "/big", 16, 8));
    }

    [Fact]
    public async Task AnOffsetWriteDoesNotTruncate()
    {
        Process process = await BootWithDriveAsync();
        await WriteAsync(process, Drive + "/file", "abcdef");
        int fd = await process.OpenAsync(Drive + "/file", NinePConstants.OWRITE);
        try
        {
            await process.PWriteAsync(fd, "XY"u8.ToArray(), 3);
        }
        finally
        {
            await process.CloseAsync(fd);
        }

        Assert.Equal("abcXYf", await ReadTextAsync(process, Drive + "/file", 0, 16));
        Assert.Equal(6u, (await process.StatAsync(Drive + "/file")).Length);
    }

    [Fact]
    public async Task FuzzedOffsetsAndLengthsAreBoundedByTheFile()
    {
        Process process = await BootWithDriveAsync();
        string path = Drive + "/fuzz";
        byte[] content = new byte[64];
        for (int index = 0; index < content.Length; index++)
        {
            content[index] = (byte)(index * 7);
        }

        await WriteAsync(process, path, content);
        var random = new Random(1234);
        for (int step = 0; step < 200; step++)
        {
            long offset = random.Next(0, 96);
            int count = random.Next(0, 32);
            string actual = Encoding.Latin1.GetString((await ReadAtAsync(process, path, offset, count)).Span);
            string expected = Encoding.Latin1.GetString(
                content,
                (int)Math.Min(offset, content.Length),
                (int)Math.Max(0, Math.Min(count, content.Length - offset)));
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public async Task RandomOperationsMatchAnInMemoryModel()
    {
        string[] names = ["a", "b", "c"];
        var model = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var random = new Random(99);
        Process process = await BootWithDriveAsync();
        for (int step = 0; step < 80; step++)
        {
            string name = names[random.Next(names.Length)];
            string path = Drive + "/" + name;
            switch (random.Next(3))
            {
                case 0:
                case 1:
                    byte[] value = new byte[random.Next(0, 12)];
                    random.NextBytes(value);
                    int fd = await OpenOrCreateAsync(process, path);
                    int offset = random.Next(0, 16);
                    try
                    {
                        await process.PWriteAsync(fd, value, offset);
                    }
                    finally
                    {
                        await process.CloseAsync(fd);
                    }

                    model.TryGetValue(name, out byte[]? current);
                    current ??= [];
                    if (offset + value.Length > current.Length)
                    {
                        Array.Resize(ref current, offset + value.Length);
                    }

                    value.CopyTo(current, offset);
                    model[name] = current;
                    break;
                case 2:
                    if (model.TryGetValue(name, out byte[]? expected))
                    {
                        Assert.Equal(
                            Encoding.Latin1.GetString(expected),
                            Encoding.Latin1.GetString((await ReadAtAsync(process, path, 0, 128)).Span));
                    }

                    break;
            }
        }
    }

    [Fact]
    public async Task SnapshotRestoreAndPersistRoundTrip()
    {
        Process process = await BootWithDriveAsync();
        await WriteAsync(process, Drive + "/one", "one");
        await WriteAsync(process, Drive + "/dir/two", "two");
        IReadOnlyList<DriveEntry> entries = await LocalDrive.SnapshotAsync(process, Root);
        Assert.Equal(2, entries.Count);

        var store = new MemoryDriveStore();
        await LocalDrive.PersistAsync(process, Root, store);
        Assert.Equal(2, (await store.ListAsync()).Count);

        Process reloaded = await BootWithDriveAsync();
        await LocalDrive.RestoreAsync(reloaded, Root, await store.ListAsync());
        Assert.Equal("one", await ReadTextAsync(reloaded, Drive + "/one", 0, 16));
        Assert.Equal("two", await ReadTextAsync(reloaded, Drive + "/dir/two", 0, 16));
    }

    [Fact]
    public async Task ExportAndImportRoundTrip()
    {
        Process process = await BootWithDriveAsync();
        await WriteAsync(process, Drive + "/export", "payload");
        string json = await LocalDrive.ExportAsync(process, Root);
        Assert.Contains("payload", json, StringComparison.Ordinal);

        Process reloaded = await BootWithDriveAsync();
        await LocalDrive.ImportAsync(reloaded, Root, json);
        Assert.Equal("payload", await ReadTextAsync(reloaded, Drive + "/export", 0, 16));
    }

    [Fact]
    public async Task AStorePathCannotEscapeTheDrive()
    {
        Process process = await BootWithDriveAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => LocalDrive.RestoreAsync(
            process, Root, [new DriveEntry("../escape", "x"u8.ToArray())]));
    }

    private static async Task<Process> BootWithDriveAsync()
    {
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync();
        await process.CreateAsync("/bin/base", NinePConstants.OREAD, 0x800001FFU);
        await VpsTrees.SetupAsync(process, Root);
        return process;
    }

    private static async Task WriteAsync(Process process, string path, string text)
        => await WriteAsync(process, path, Encoding.UTF8.GetBytes(text));

    private static async Task WriteAsync(Process process, string path, byte[] data)
    {
        int fd = await OpenOrCreateAsync(process, path);
        try
        {
            await process.PWriteAsync(fd, data, 0);
        }
        finally
        {
            await process.CloseAsync(fd);
        }
    }

    private static async Task<int> OpenOrCreateAsync(Process process, string path)
    {
        try
        {
            return await process.OpenAsync(path, NinePConstants.OWRITE);
        }
        catch (SyscallException)
        {
            return await process.CreateAsync(path, NinePConstants.OWRITE, 0b110_100_100);
        }
    }

    private static async Task<string> ReadTextAsync(Process process, string path, long offset, int count)
        => Encoding.UTF8.GetString((await ReadAtAsync(process, path, offset, count)).Span);

    private static async Task<ReadOnlyMemory<byte>> ReadAtAsync(Process process, string path, long offset, int count)
    {
        int fd = await process.OpenAsync(path, NinePConstants.OREAD);
        try
        {
            return await process.PReadAsync(fd, count, offset);
        }
        finally
        {
            await process.CloseAsync(fd);
        }
    }

    private sealed class MemoryDriveStore : IDriveStore
    {
        private IReadOnlyList<DriveEntry> entries = [];

        public Task<IReadOnlyList<DriveEntry>> ListAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(entries);

        public Task ReplaceAsync(IReadOnlyList<DriveEntry> value, CancellationToken cancellationToken = default)
        {
            entries = value.Select(entry => new DriveEntry(entry.Path, entry.Data.ToArray())).ToArray();
            return Task.CompletedTask;
        }
    }
}
