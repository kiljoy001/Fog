using NinePSharp.Fog;
using NinePSharp.Fog.Server;

namespace FogV64Host;

/// <summary>
/// Fog's <see cref="FogFileTree"/> over the files staged for the browser host.
/// The tree is read-only: FogSession has no create/remove/wstat path, and the
/// diagnostic Harvey boot only walks, opens, reads, stats and clunks.
/// </summary>
public sealed class BrowserFogTree : FogFileTree
{
    private sealed class Entry
    {
        public required FogFileNode Node { get; init; }

        public ulong Parent { get; init; }

        public Dictionary<string, ulong> Children { get; } = new(StringComparer.Ordinal);

        public byte[]? Content { get; init; }
    }

    private readonly object gate = new();
    private readonly Dictionary<ulong, Entry> entries = new();
    private readonly Dictionary<string, ulong> paths = new(StringComparer.Ordinal);
    private ulong next = 1;

    public BrowserFogTree()
    {
        Root = AddDirectory(string.Empty).Node;
    }

    public override FogFileNode Root { get; }

    public void EnsureDirectory(string path)
    {
        var current = string.Empty;
        foreach (var name in Parts(path))
        {
            var nextPath = current.Length == 0 ? name : current + "/" + name;
            if (!paths.ContainsKey(nextPath))
            {
                AddDirectory(nextPath);
            }

            current = nextPath;
        }
    }

    public void AddFile(string path, byte[] content)
    {
        lock (gate)
        {
            var parts = Parts(path).ToArray();
            if (parts.Length == 0)
            {
                throw new ArgumentException("a file needs a name", nameof(path));
            }

            var parentPath = string.Join('/', parts[..^1]);
            EnsureDirectory(parentPath);
            var parent = entries[paths[parentPath]];
            if (parent.Children.ContainsKey(parts[^1]))
            {
                throw new ArgumentException($"duplicate path {path}", nameof(path));
            }

            var qid = next++;
            var node = new FogFileNode(qid, parts[^1], false);
            parent.Children.Add(parts[^1], qid);
            entries.Add(qid, new Entry { Node = node, Parent = parent.Node.QidPath, Content = content });
            paths.Add(string.Join('/', parts), qid);
        }
    }

    public override FogFileNode Walk(FogPrincipal principal, FogFileNode directory, string name)
    {
        lock (gate)
        {
            Check(principal, directory);
            var entry = entries[directory.QidPath];
            if (name == ".")
            {
                return directory;
            }

            if (name == "..")
            {
                return entry.Parent == 0 ? directory : entries[entry.Parent].Node;
            }

            return entry.Children.TryGetValue(name, out var qid)
                ? entries[qid].Node
                : throw new FogException("no-such-file");
        }
    }

    public override IReadOnlyList<FogFileNode> List(FogPrincipal principal, FogFileNode directory)
    {
        lock (gate)
        {
            Check(principal, directory);
            return entries[directory.QidPath].Children.Values.Select(qid => entries[qid].Node).ToArray();
        }
    }

    public override void Check(FogPrincipal principal, FogFileNode node)
    {
        lock (gate)
        {
            if (!entries.TryGetValue(node.QidPath, out var entry) || entry.Node != node)
            {
                throw new FogException("denied");
            }
        }
    }

    public override FogOpenFile Open(FogPrincipal principal, string session, FogFileNode node, byte mode, long snapshotBudget)
    {
        lock (gate)
        {
            Check(principal, node);
            if (node.Directory)
            {
                throw new FogException("denied");
            }

            var content = entries[node.QidPath].Content ?? [];
            if (content.LongLength > snapshotBudget)
            {
                throw new FogException("snapshot-limit");
            }

            return new FogOpenFile(snapshot: content);
        }
    }

    public override void CloseSession(string session)
    {
    }

    private Entry AddDirectory(string path)
    {
        var existing = paths.TryGetValue(path, out var qid) ? entries[qid] : null;
        if (existing is not null)
        {
            return existing;
        }

        var parts = Parts(path).ToArray();
        var parentPath = parts.Length == 0 ? string.Empty : string.Join('/', parts[..^1]);
        Entry? parent = null;
        if (parts.Length > 0)
        {
            parent = AddDirectory(parentPath);
        }

        var id = next++;
        var name = parts.Length == 0 ? "/" : parts[^1];
        var node = new FogFileNode(id, name, true);
        var entry = new Entry { Node = node, Parent = parent?.Node.QidPath ?? 0 };
        entries.Add(id, entry);
        paths.Add(path, id);
        if (parent is not null)
        {
            parent.Children.Add(name, id);
        }

        return entry;
    }

    private static IEnumerable<string> Parts(string path) =>
        path.Split('/', StringSplitOptions.RemoveEmptyEntries);
}
