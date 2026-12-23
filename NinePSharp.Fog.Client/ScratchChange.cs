namespace NinePSharp.Fog.Client;

// A change the host made to a seeded fork: a file or directory added (a), changed (m) or removed
// (d), by its path under the fork's root, its names joined by slashes, which no gefs name holds.
internal sealed record ScratchChange(char Kind, string Path, bool IsDirectory);
