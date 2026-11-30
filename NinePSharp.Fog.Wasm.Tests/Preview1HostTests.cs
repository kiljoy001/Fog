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
}
