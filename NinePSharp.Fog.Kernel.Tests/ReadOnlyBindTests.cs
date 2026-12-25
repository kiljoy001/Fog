using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using Xunit;

namespace NinePSharp.Fog.Kernel.Tests;

/// <summary>
/// Inferno's MREADONLY, which Dis programs pass to bind and mount: what is reached through the
/// bind reads as before and is never changed through it, with the kernel's own texts.
/// </summary>
public sealed class ReadOnlyBindTests
{
    [Fact]
    public async Task AFileReachedThroughAReadOnlyBindIsReadAndNeverChanged()
    {
        Process init = await BootAsync();
        await MakeAsync(init);
        await init.BindAsync("/ro-src", "/ro-mnt", MountFlags.Replace | MountFlags.ReadOnly);

        int read = await init.OpenAsync("/ro-mnt/file", NinePConstants.OREAD);
        Assert.Equal("x\n", System.Text.Encoding.UTF8.GetString((await init.ReadAsync(read, 10)).Span));
        await init.CloseAsync(read);

        foreach (int mode in (int[])[NinePConstants.OWRITE, NinePConstants.ORDWR, NinePConstants.OREAD | NinePConstants.OTRUNC, NinePConstants.OREAD | NinePConstants.ORCLOSE])
        {
            SyscallException open = await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync("/ro-mnt/file", mode));
            Assert.Equal("permission denied: '/ro-mnt/file'", open.Message);
        }

        SyscallException create = await Assert.ThrowsAsync<SyscallException>(async () => await init.CreateAsync("/ro-mnt/sub/new", NinePConstants.OWRITE, 0b110_110_110));
        Assert.Equal("permission denied: '/ro-mnt/sub/new'", create.Message);
        SyscallException remove = await Assert.ThrowsAsync<SyscallException>(async () => await init.RemoveAsync("/ro-mnt/file"));
        Assert.Equal("permission denied: '/ro-mnt/file'", remove.Message);
        SyscallException wstat = await Assert.ThrowsAsync<SyscallException>(async () => await init.WStatAsync("/ro-mnt/file", Mode(0b110_000_000)));
        Assert.Equal("permission denied: '/ro-mnt/file'", wstat.Message);
        SyscallException mountPoint = await Assert.ThrowsAsync<SyscallException>(async () => await init.RemoveAsync("/ro-mnt"));
        Assert.Equal("permission denied: '/ro-mnt'", mountPoint.Message);

        // The same files reached around the bind change as before.
        int write = await init.OpenAsync("/ro-src/file", NinePConstants.OWRITE | NinePConstants.OTRUNC);
        await init.CloseAsync(write);
        await init.CloseAsync(await init.CreateAsync("/ro-src/sub/new", NinePConstants.OWRITE, 0b110_110_110));
        await init.RemoveAsync("/ro-src/sub/new");
    }

    [Fact]
    public async Task AReadOnlyBindCreatesNothingAtItsMountPoint()
    {
        Process init = await BootAsync();
        await MakeAsync(init);
        await init.BindAsync("/ro-src", "/ro-mnt", MountFlags.Replace | MountFlags.ReadOnly);

        SyscallException create = await Assert.ThrowsAsync<SyscallException>(async () => await init.CreateAsync("/ro-mnt/new", NinePConstants.OWRITE, 0b110_110_110));
        Assert.Equal("mounted directory forbids creation: '/ro-mnt/new'", create.Message);
    }

    // A mount point's flags are those of the mount it crossed, not of one made later on the
    // directory it leads to: /ro-dir bound on /rw-mnt, then itself made the mount point of a
    // read-only bind, is still removed through /rw-mnt, as the remove of /rw-mnt is of /ro-dir.
    [Fact]
    public async Task AMountPointIsJudgedByTheMountItCrossedNotByOneOnWhatItLeadsTo()
    {
        Process init = await BootAsync();
        await MakeAsync(init);
        foreach (string dir in (string[])["/ro-dir", "/rw-mnt"])
        {
            await init.CloseAsync(await init.CreateAsync(dir, NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_101));
        }

        await init.BindAsync("/ro-dir", "/rw-mnt", MountFlags.Replace);
        await init.BindAsync("/ro-src", "/ro-dir", MountFlags.Replace | MountFlags.ReadOnly);

        await init.RemoveAsync("/rw-mnt");

        SyscallException gone = await Assert.ThrowsAsync<SyscallException>(async () => await init.StatAsync("/ro-dir"));
        Assert.Equal("file does not exist: '/ro-dir'", gone.Message);
    }

    // bindmount's Ebadarg: a member both creating and read-only, or a flag it does not know.
    [Theory]
    [InlineData(MountFlags.Create | MountFlags.ReadOnly)]
    [InlineData((MountFlags)32)]
    public async Task FlagsBindDoesNotTakeAreABadArgument(MountFlags flags)
    {
        Process init = await BootAsync();
        await MakeAsync(init);

        SyscallException bind = await Assert.ThrowsAsync<SyscallException>(async () => await init.BindAsync("/ro-src", "/ro-mnt", flags));
        Assert.Equal(Errors.BadArg, bind.Message);
    }

    // A bind of what was reached read-only is read-only, and so permits no creation.
    [Fact]
    public async Task ABindOfAReadOnlyDirectoryIsReadOnly()
    {
        Process init = await BootAsync();
        await MakeAsync(init);
        await init.CloseAsync(await init.CreateAsync("/ro-again", NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_101));
        await init.BindAsync("/ro-src", "/ro-mnt", MountFlags.Replace | MountFlags.ReadOnly);
        await init.BindAsync("/ro-mnt", "/ro-again", MountFlags.Replace | MountFlags.Create);

        SyscallException open = await Assert.ThrowsAsync<SyscallException>(async () => await init.OpenAsync("/ro-again/file", NinePConstants.OWRITE));
        Assert.Equal("permission denied: '/ro-again/file'", open.Message);
        SyscallException create = await Assert.ThrowsAsync<SyscallException>(async () => await init.CreateAsync("/ro-again/new", NinePConstants.OWRITE, 0b110_110_110));
        Assert.Equal("mounted directory forbids creation: '/ro-again/new'", create.Message);
    }

    // chmod's wstat: the null dir with only the mode given.
    private static Stat Mode(uint mode)
    {
        Stat d = Process.NullDir;
        return new Stat(0, d.Type, d.Dev, d.Qid, mode, d.Atime, d.Mtime, d.Length, d.Name, d.Uid, d.Gid, d.Muid);
    }

    private static async Task MakeAsync(Process init)
    {
        foreach (string dir in (string[])["/ro-src", "/ro-src/sub", "/ro-mnt"])
        {
            await init.CloseAsync(await init.CreateAsync(dir, NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_101));
        }

        int fd = await init.CreateAsync("/ro-src/file", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(fd, "x\n"u8.ToArray());
        await init.CloseAsync(fd);
    }

    private static async Task<Process> BootAsync()
    {
        var files = new RamFs("ram", "#R", "glenda");
        var kernel = new FogKernel(new Dictionary<string, ProgramMain>(), files, files.Root, "glenda");
        return await kernel.BootAsync();
    }
}
