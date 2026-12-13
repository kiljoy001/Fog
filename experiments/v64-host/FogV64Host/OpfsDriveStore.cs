using System.Text.Json;
using Microsoft.JSInterop;
using NinePSharp.Fog.Server;

namespace FogV64Host;

/// <summary>The browser OPFS folder behind the page drive.</summary>
public sealed class OpfsDriveStore(IJSRuntime js) : IDriveStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<DriveEntry>> ListAsync(CancellationToken cancellationToken = default)
    {
        string json = await js.InvokeAsync<string>("halathaDrive.list");
        DriveExportRow[] rows = JsonSerializer.Deserialize<DriveExportRow[]>(json, JsonOptions) ?? [];
        return rows
            .Select(row => new DriveEntry(row.Path, Convert.FromBase64String(row.Data)))
            .ToArray();
    }

    public async Task ReplaceAsync(
        IReadOnlyList<DriveEntry> entries,
        CancellationToken cancellationToken = default)
    {
        DriveExportRow[] rows = entries
            .Select(entry => new DriveExportRow(entry.Path, Convert.ToBase64String(entry.Data)))
            .ToArray();
        await js.InvokeAsync<bool>("halathaDrive.replace", JsonSerializer.Serialize(rows, JsonOptions));
    }
}
