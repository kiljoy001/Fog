using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Server;

/// <summary>
/// The page user drive: the ram directory served at /n/local is mirrored from
/// and to an OPFS folder, so the guest keeps normal file semantics while the
/// data survives a reload.
/// </summary>
public static class LocalDrive
{
    public const string RelativePath = "ram/n/local";

    public static Task<IReadOnlyList<DriveEntry>> SnapshotAsync(
        Process process,
        string root,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException("local drive snapshot");

    public static Task RestoreAsync(
        Process process,
        string root,
        IReadOnlyList<DriveEntry> entries,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException("local drive restore");

    public static Task PersistAsync(
        Process process,
        string root,
        IDriveStore store,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException("local drive persist");

    public static Task<string> ExportAsync(
        Process process,
        string root,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException("local drive export");

    public static Task ImportAsync(
        Process process,
        string root,
        string json,
        CancellationToken cancellationToken = default)
        => throw new NotImplementedException("local drive import");
}
