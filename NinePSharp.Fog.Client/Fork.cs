using System.Collections.Concurrent;
using NinePSharp.Constants;
using NinePSharp.Fog.Gefs;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Client;

// One session's tree in the scratch store, as the operations on it are made.
internal sealed class Fork(GefsFs fs, string label, string user)
{
    private readonly ConcurrentDictionary<ulong, ResourceHandle> seen = new();
    private long sequence;

    internal GefsFs Fs => fs;

    internal string Label => label;

    // The fork's seed, as it was copied in, when it was not blank, and the directory it was copied from.
    internal Fork? Seed { get; set; }

    internal string? SeedRoot { get; set; }

    // What the seed left out: a name gefs refuses, or a file that could not be read.
    internal List<string> Left { get; } = [];

    internal ResourceOperationContext Context()
        => new(new ResourceOperationId(label, (ulong)Interlocked.Increment(ref sequence)), 0, user);

    internal GefsNode Root(string name) => new(this, fs.Root, name);

    internal void Seen(ResourceHandle handle) => seen[handle.Identity.Path] = handle;

    // An open that truncates: the file a marked qid names emptied, as gefs's open with OTRUNC does.
    internal async Task TruncateAsync(ulong qid, CancellationToken ct)
    {
        if ((qid & GefsNode.Mark) == 0 || !seen.TryGetValue(qid & ~GefsNode.Mark, out ResourceHandle? handle))
        {
            return;
        }

        ResourceOpenHandle open = await fs.OpenAsync(handle, NinePConstants.OWRITE | NinePConstants.OTRUNC, Context(), ct);
        await fs.ClunkAsync(open, Context(), ct);
    }
}
