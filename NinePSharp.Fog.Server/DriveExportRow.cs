namespace NinePSharp.Fog.Server;

/// <summary>One file in an exported drive archive; data is base64.</summary>
public sealed record DriveExportRow(string Path, string Data);
