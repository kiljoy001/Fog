using System.Reflection;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// sort's temporary file naming and default directory.
public sealed class SortCommandTests
{
    [Fact]
    public async Task DefaultTemporaryFileIsUnderTmp()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        object sort = Activator.CreateInstance(typeof(Sort), BindingFlags.Instance | BindingFlags.NonPublic, null, [init], null)!;
        MethodInfo tempfile = typeof(Sort).GetMethod("TempfileAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task<string> name = (Task<string>)tempfile.Invoke(sort, [0])!;

        string path = await name;

        Assert.Equal($"/tmp/sort.{init.Pid % 10000:D4}.0000", path);
    }
}
