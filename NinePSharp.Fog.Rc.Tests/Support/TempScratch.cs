using NinePSharp.Fog.Client;

namespace NinePSharp.Fog.Rc.Tests.Support;

// A scratch store of a test's own, in a directory of its own that goes with it.
internal sealed class TempScratch : IDisposable
{
    private readonly string directory = System.IO.Directory.CreateTempSubdirectory("fog-scratch-").FullName;
    private Scratch? scratch;

    public string Path => System.IO.Path.Combine(directory, "scratch.gefs");

    public Scratch Store => scratch ??= Scratch.Open(Path, "glenda", TimeProvider.System);

    public void Dispose()
    {
        scratch?.Dispose();
        System.IO.Directory.Delete(directory, recursive: true);
    }

    // A blank fork, or one seeded with the directory given.
    public Task<Fork> ForkAsync(string? seed = null) => Store.ForkAsync(seed, CancellationToken.None);

    // The store closed, as fog closes it at a session's end, and opened again.
    public Scratch Reopen()
    {
        scratch?.Dispose();
        scratch = null;
        return Store;
    }
}
