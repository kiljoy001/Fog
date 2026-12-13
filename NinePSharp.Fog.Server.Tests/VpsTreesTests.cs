using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Server;
using NinePSharp.Messages;
using Xunit;

namespace NinePSharp.Fog.Server.Tests;

public sealed class VpsTreesTests
{
    private const string Root = "/bin/base/vps";

    [Theory]
    [InlineData("home")]
    [InlineData("tmp")]
    [InlineData("var")]
    [InlineData("n")]
    public async Task EveryWritableTreeAcceptsCreateWriteReadAndRemove(string tree)
    {
        Process process = await BootWithTreesAsync();
        string path = $"{Root}/{tree}/probe";

        int fd = await process.CreateAsync(path, NinePConstants.OWRITE, 0b110_100_100);
        await process.PWriteAsync(fd, "hello\n"u8.ToArray(), 0);
        await process.CloseAsync(fd);

        Assert.Equal("hello\n", await ReadTextAsync(process, path, 0, 64));

        await process.RemoveAsync(path);
        await Assert.ThrowsAsync<SyscallException>(() => process.StatAsync(path).AsTask());
    }

    [Fact]
    public async Task N_Is_The_Ram_Tree_Not_The_Root_Directory()
    {
        Process process = await BootWithTreesAsync();
        string path = $"{Root}/n/probe";

        int fd = await process.CreateAsync(path, NinePConstants.OWRITE, 0b110_100_100);
        await process.PWriteAsync(fd, "n-tree\n"u8.ToArray(), 0);
        await process.CloseAsync(fd);

        Assert.Equal("n-tree\n", await ReadTextAsync(process, $"{Root}/ram/n/probe", 0, 64));
    }

    [Fact]
    public async Task FogServicesRemainBoundUnderN()
    {
        Process process = await BootWithTreesAsync();
        Assert.Equal(VpsTrees.Notice, await ReadTextAsync(process, $"{Root}/n/host/notice", 0, 128));
        Assert.Equal(VpsTrees.Proof, await ReadTextAsync(process, $"{Root}/n/host/proof", 0, 128));
    }

    [Fact]
    public async Task EveryExpectedDirectoryExists()
    {
        Process process = await BootWithTreesAsync();
        string[] expected =
        [
            "host", "host/clip", "host/downloads", "host/fetch", "host/fido",
            "host/ipfs", "host/ipfs/out", "host/net", "host/uploads", "host/usb",
            "host/app", "n", "n/host", "ram", "ram/home", "ram/tmp", "ram/var",
            "ram/n", "ram/n/host", "ram/n/local", "ram/n/ttf", "ram/n/vp98", "ram/n/o9irc",
            "ram/n/devices",
        ];
        foreach (string directory in expected)
        {
            Stat stat = await process.StatAsync($"{Root}/{directory}");
            Assert.True(VpsTrees.IsDirectory(stat), directory);
        }
    }

    [Fact]
    public async Task InitialFilesHaveTheirDocumentedContents()
    {
        Process process = await BootWithTreesAsync();
        Assert.Equal("online\n", await ReadTextAsync(process, $"{Root}/host/net/status", 0, 64));
        Assert.Equal(VpsTrees.Notice, await ReadTextAsync(process, $"{Root}/host/notice", 0, 128));
        Assert.Equal(VpsTrees.Proof, await ReadTextAsync(process, $"{Root}/proof", 0, 128));
        Assert.Equal(VpsTrees.Proof, await ReadTextAsync(process, $"{Root}/host/proof", 0, 128));
    }

    [Fact]
    public async Task RamTreeTestFixtureIsStaged()
    {
        Process process = await BootWithTreesAsync();
        string text = await ReadTextAsync(process, $"{Root}/host/ram-tree-test.rc", 0, 4096);
        Assert.Equal(VpsTrees.RamTreeTestScript, text);
        Assert.EndsWith("\n", VpsTrees.RamTreeTestScript, StringComparison.Ordinal);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        foreach (string tree in new[] { "home", "tmp", "var", "n" })
        {
            Assert.Contains($"echo first > /{tree}/m1", text, StringComparison.Ordinal);
            Assert.Contains($"echo second >> /{tree}/m1", text, StringComparison.Ordinal);
            Assert.Contains($"cat /{tree}/m1 > /{tree}/m1.evidence", text, StringComparison.Ordinal);
            Assert.Contains($"rm /{tree}/m1", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DriveTestFixtureIsStaged()
    {
        Process process = await BootWithTreesAsync();
        string text = await ReadTextAsync(process, $"{Root}/host/drive", 0, 4096);
        Assert.Equal(VpsTrees.DriveTestScript, text);
        Assert.EndsWith("\n", VpsTrees.DriveTestScript, StringComparison.Ordinal);
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
        Assert.Contains("echo first > /n/local/m1", text, StringComparison.Ordinal);
        Assert.Contains("echo second >> /n/local/m1", text, StringComparison.Ordinal);
        Assert.Contains("cat /n/local/m1 > /n/local/m1.evidence", text, StringComparison.Ordinal);
        Assert.Contains("dd -if /n/local/m1 -of /n/local/range", text, StringComparison.Ordinal);
        Assert.Contains("dd -if /n/local/mark -of /n/local/m1", text, StringComparison.Ordinal);
        Assert.Contains("rm /n/local/m1", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SetupIsIdempotent()
    {
        Process process = await BootWithTreesAsync();
        await VpsTrees.SetupAsync(process, Root);
        Assert.Equal(VpsTrees.Notice, await ReadTextAsync(process, $"{Root}/n/host/notice", 0, 128));
        Assert.Equal(VpsTrees.Proof, await ReadTextAsync(process, $"{Root}/proof", 0, 128));
    }

    [Fact]
    public async Task HostBindReplacesTheRamHostDirectory()
    {
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync();
        await process.CreateAsync("/bin/base", NinePConstants.OREAD, 0x800001FFU);
        await VpsTrees.CreateAsync(process, Root);
        int fd = await process.CreateAsync(
            $"{Root}/ram/n/host/hidden", NinePConstants.OWRITE, 0b110_100_100);
        await process.PWriteAsync(fd, "ram\n"u8.ToArray(), 0);
        await process.CloseAsync(fd);

        await VpsTrees.BindAsync(process, Root);

        await Assert.ThrowsAsync<SyscallException>(
            () => process.StatAsync($"{Root}/n/host/hidden").AsTask());
        Assert.Equal(VpsTrees.Notice, await ReadTextAsync(process, $"{Root}/n/host/notice", 0, 128));
    }

    [Fact]
    public void CombineKeepsTheRootContract()
    {
        Assert.Equal("/a", VpsTrees.Combine("/", "a"));
        Assert.Equal("/root/a", VpsTrees.Combine("/root", "a"));
        Assert.Equal("/root/a", VpsTrees.Combine("/root", "/a/"));
        Assert.Equal("/root", VpsTrees.Combine("/root", string.Empty));
    }

    [Fact]
    public async Task IsDirectoryDistinguishesDirectoriesFromFiles()
    {
        Process process = await BootWithTreesAsync();
        Assert.True(VpsTrees.IsDirectory(await process.StatAsync(Root)));
        Assert.False(VpsTrees.IsDirectory(await process.StatAsync($"{Root}/proof")));
    }

    [Fact]
    public async Task GuestCanCreateThroughTheHostMount()
    {
        Process process = await BootWithTreesAsync();
        string path = $"{Root}/n/host/fromguest";
        int fd = await process.CreateAsync(path, NinePConstants.OWRITE, 0b110_100_100);
        await process.PWriteAsync(fd, "guest\n"u8.ToArray(), 0);
        await process.CloseAsync(fd);

        Assert.Equal("guest\n", await ReadTextAsync(process, path, 0, 64));
        await process.RemoveAsync(path);
    }

    [Fact]
    public async Task RandomOperationsMatchAnInMemoryModel()
    {
        string[] files = ["a", "b", "d/c"];
        foreach (int seed in new[] { 7, 19, 31 })
        {
            Process process = await BootWithTreesAsync();
            await process.CreateAsync($"{Root}/home/d", NinePConstants.OREAD, 0x800001FFU);
            var model = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var random = new Random(seed);
            for (int step = 0; step < 80; step++)
            {
                string name = files[random.Next(files.Length)];
                string path = $"{Root}/home/{name}";
                switch (random.Next(4))
                {
                    case 0:
                    case 1:
                        await WriteStepAsync(process, model, path, random);
                        break;
                    case 2:
                        await ReadStepAsync(process, model, path, random);
                        break;
                    default:
                        if (model.Remove(name))
                        {
                            await process.RemoveAsync(path);
                        }

                        break;
                }
            }
        }
    }

    private static async Task<Process> BootWithTreesAsync()
    {
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda").BootAsync();
        await process.CreateAsync("/bin/base", NinePConstants.OREAD, 0x800001FFU);
        await VpsTrees.SetupAsync(process, Root);
        return process;
    }

    private static async Task WriteStepAsync(
        Process process, Dictionary<string, byte[]> model, string path, Random random)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        byte[] value = new byte[random.Next(0, 9)];
        random.NextBytes(value);
        model.TryGetValue(name, out byte[]? current);
        current ??= [];
        int offset = random.Next(0, Math.Min(current.Length + 2, 12));
        int fd;
        try
        {
            fd = await process.OpenAsync(path, NinePConstants.OWRITE);
        }
        catch (SyscallException)
        {
            fd = await process.CreateAsync(path, NinePConstants.OWRITE, 0b110_100_100);
        }

        try
        {
            await process.PWriteAsync(fd, value, offset);
        }
        finally
        {
            await process.CloseAsync(fd);
        }

        int end = offset + value.Length;
        if (end > current.Length)
        {
            Array.Resize(ref current, end);
        }

        value.CopyTo(current, offset);
        model[name] = current;
    }

    private static async Task ReadStepAsync(
        Process process, Dictionary<string, byte[]> model, string path, Random random)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        if (!model.TryGetValue(name, out byte[]? current))
        {
            return;
        }

        int offset = random.Next(0, Math.Min(current.Length + 2, 12));
        int count = random.Next(0, 9);
        int fd = await process.OpenAsync(path, NinePConstants.OREAD);
        try
        {
            ReadOnlyMemory<byte> data = await process.PReadAsync(fd, count, offset);
            int expectedLength = Math.Min(count, Math.Max(0, current.Length - offset));
            byte[] expected = offset < current.Length
                ? current.AsSpan(offset, expectedLength).ToArray()
                : [];
            Assert.Equal(expected, data.ToArray());
        }
        finally
        {
            await process.CloseAsync(fd);
        }
    }

    private static async Task<string> ReadTextAsync(Process process, string path, long offset, int count)
    {
        int fd = await process.OpenAsync(path, NinePConstants.OREAD);
        try
        {
            ReadOnlyMemory<byte> data = await process.PReadAsync(fd, count, offset);
            return Encoding.UTF8.GetString(data.Span);
        }
        finally
        {
            await process.CloseAsync(fd);
        }
    }
}
