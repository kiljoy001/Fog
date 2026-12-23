using NinePSharp.Constants;
using NinePSharp.Fog;
using NinePSharp.Fog.Server;

namespace FogV64Host;

/// <summary>
/// Fog's <see cref="FogFileTree"/> over the files staged for the browser host.
/// FogSession has no create/remove/wstat path, so the tree pre-creates the one
/// writable file and opens it with a write delegate; everything else is read-only.
/// </summary>
public sealed class BrowserFogTree : FogFileTree
{
    private sealed class Entry
    {
        public required FogFileNode Node { get; init; }

        public required string Path { get; init; }

        public ulong Parent { get; init; }

        public Dictionary<string, ulong> Children { get; } = new(StringComparer.Ordinal);

        public byte[] Content { get; set; } = [];
    }

    private readonly object gate = new();
    private readonly Dictionary<ulong, Entry> entries = new();
    private readonly Dictionary<string, ulong> paths = new(StringComparer.Ordinal);
    private readonly HashSet<string> opened = new(StringComparer.Ordinal);
    private ulong next = 1;

    public BrowserFogTree()
    {
        Root = AddDirectory(string.Empty).Node;
    }

    public override FogFileNode Root { get; }

    public IReadOnlyList<string> Opened
    {
        get
        {
            lock (gate)
            {
                return opened.Order(StringComparer.Ordinal).ToArray();
            }
        }
    }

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
            var fullPath = string.Join('/', parts);
            var node = new FogFileNode(qid, parts[^1], false);
            parent.Children.Add(parts[^1], qid);
            entries.Add(qid, new Entry { Node = node, Path = fullPath, Parent = parent.Node.QidPath, Content = content });
            paths.Add(fullPath, qid);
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

            var entry = entries[node.QidPath];
            opened.Add(entry.Path);
            if ((mode & NinePConstants.OTRUNC) != 0)
            {
                entry.Content = [];
            }

            var content = entry.Content;
            if (content.LongLength > snapshotBudget)
            {
                throw new FogException("snapshot-limit");
            }

            return new FogOpenFile(
                snapshot: content.ToArray(),
                write: (offset, data, _) => Task.FromResult(Write(entry, offset, data)));
        }
    }

    public byte[] ReadFile(string path)
    {
        lock (gate)
        {
            var parts = Parts(path).ToArray();
            if (parts.Length == 0 || !paths.TryGetValue(string.Join('/', parts), out var qid) ||
                entries[qid].Node.Directory)
            {
                throw new FogException("no-such-file");
            }

            return entries[qid].Content.ToArray();
        }
    }

    public override void CloseSession(string session)
    {
    }

    private uint Write(Entry entry, ulong offset, ReadOnlyMemory<byte> data)
    {
        lock (gate)
        {
            if (offset > int.MaxValue || data.Length > int.MaxValue - (int)offset)
            {
                throw new FogException("file-too-large");
            }

            var content = entry.Content;
            var end = (int)offset + data.Length;
            if (end > content.Length)
            {
                Array.Resize(ref content, end);
                entry.Content = content;
            }

            data.Span.CopyTo(content.AsSpan((int)offset));
            return (uint)data.Length;
        }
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
        var entry = new Entry { Node = node, Path = path, Parent = parent?.Node.QidPath ?? 0 };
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
