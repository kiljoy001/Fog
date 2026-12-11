using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class Preview1HostTests
{
    [Theory]
    [InlineData("file does not exist", (int)Errno.Noent)]
    [InlineData("file already exists", (int)Errno.Exist)]
    [InlineData("permission denied", (int)Errno.Acces)]
    [InlineData("file is a directory", (int)Errno.Isdir)]
    [InlineData("not a directory", (int)Errno.Notdir)]
    [InlineData("file system full", (int)Errno.Nospc)]
    [InlineData("mounted directory forbids creation: 'new'", (int)Errno.Rofs)]
    [InlineData("i/o timeout", (int)Errno.Io)]
    [InlineData("anything else", (int)Errno.Io)]
    public void KernelErrorsBecomePreview1Errnos(string error, int errno)
        => Assert.Equal((Errno)errno, Preview1Host.Map(error));

    [Fact]
    public void TheResourceFullErrorIsTheKernelsOwnString()
        => Assert.Equal(Errors.NoSpace, "file system full");

    [Theory]
    [InlineData(Errors.BadFd, (int)Errno.Badf)]
    [InlineData(Errors.NotSupported, (int)Errno.Notsup)]
    [InlineData(Errors.IsDirectory, (int)Errno.Isdir)]
    [InlineData(Errors.NegativeOffset, (int)Errno.Inval)]
    [InlineData(Errors.TooLong, (int)Errno.Nametoolong)]
    [InlineData(Errors.BlankName, (int)Errno.Inval)]
    [InlineData(Errors.NoSpace, (int)Errno.Nospc)]
    [InlineData("has children", (int)Errno.Notempty)]
    public void EveryExactTableEntryMaps(string error, int errno)
        => Assert.Equal((Errno)errno, Preview1Host.Map(error));
}
