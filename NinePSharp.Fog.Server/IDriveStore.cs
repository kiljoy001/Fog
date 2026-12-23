namespace NinePSharp.Fog.Server;

/// <summary>The page-side store behind the drive: OPFS in the browser, memory in tests.</summary>
public interface IDriveStore
{
    Task<IReadOnlyList<DriveEntry>> ListAsync(CancellationToken cancellationToken = default);

    Task ReplaceAsync(IReadOnlyList<DriveEntry> entries, CancellationToken cancellationToken = default);
}
