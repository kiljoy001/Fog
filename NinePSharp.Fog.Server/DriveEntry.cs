namespace NinePSharp.Fog.Server;

/// <summary>One file in the page user drive, as an OPFS folder holds it.</summary>
public sealed record DriveEntry(string Path, byte[] Data);
