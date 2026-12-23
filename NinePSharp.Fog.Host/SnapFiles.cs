using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Gefs;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Host;

// Fog's own: a store's snapshots as files, where gefs has its console. Each mutable tree is a
// directory of three files. ctl takes "commit [name]", a snapshot of the tree as it is now;
// "rollback name", the tree put back as a commit had it, refused while any file of the tree is
// open, after a commit of the tree as it was if it changed since its last; and "drop name", a
// commit deleted. log lists the commits, oldest first; changes, what the tree changed since its
// last commit, a line for each file added (a), deleted (d) or changed (m). A commit of tree t
// named n is the snapshot labelled t@n; one given no name is numbered after the last numbered.
internal sealed class SnapFiles
{
    private const long Qroot = 0;
    private const int Qdir = 1;
    private const int Qctl = 2;
    private const int Qlog = 3;
    private const int Qchanges = 4;
    private const uint Dmdir = 0x80000000;
    private const int MaxName = 64;
    private static readonly string[] Files = ["ctl", "log", "changes"];

    private readonly GefsServer server;
    private readonly Func<string> owner;
    private readonly Dictionary<string, long> ids = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> names = [];
    private readonly SemaphoreSlim ctl = new(1, 1);

    public SnapFiles(GefsServer server, Func<string> owner)
    {
        this.server = server;
        this.owner = owner;
        Srv = new Srv
        {
            Argv0 = "gefs",
            Attach = AttachAsync,
            Walk1 = Walk1,
            Open = OpenAsync,
            Read = ReadAsync,
            Write = WriteAsync,
            Stat = StatAsync,
        };
    }

    public Srv Srv { get; }

    // A commit's name: 1 to 64 of letters, digits, '.', '_' and '-', not starting with '.'.
    internal static bool IsName(string name)
        => name.Length is > 0 and <= MaxName && name[0] != '.' && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    // What a write to a tree's ctl does, or why it would not.
    internal static async Task<string?> CtlAsync(GefsServer server, string tree, string line)
    {
        List<string> f = Kernel.Process.Tokenize(line, 3);
        try
        {
            switch (f)
            {
                case ["commit"]:
                    Commit(server, tree, Next(server, tree));
                    return null;
                case ["commit", string name]:
                    return IsName(name) ? Commit(server, tree, name) : $"bad commit name '{name}'";
                case ["rollback", string name]:
                    return await RollbackAsync(server, tree, name);
                case ["drop", string name]:
                    if (!Commits(server, tree).Contains(name))
                    {
                        return $"no commit '{name}'";
                    }

                    server.Delete($"{tree}@{name}");
                    server.Sync();
                    return null;
                default:
                    return "usage: commit [name] | rollback name | drop name";
            }
        }
        catch (GefsException error)
        {
            return error.Message;
        }
    }

    // The commits of a tree, oldest first.
    internal static List<string> Commits(GefsServer server, string tree)
        => [.. server.Labels()
            .Where(l => !l.Mutable && l.Name.StartsWith($"{tree}@", StringComparison.Ordinal))
            .OrderBy(l => l.Gen)
            .ThenBy(l => l.Name, StringComparer.Ordinal)
            .Select(l => l.Name[(tree.Length + 1)..])];

    // What the tree changed since its last commit, or since it was empty if it has none.
    internal static IReadOnlyList<string> Changes(GefsServer server, string tree)
        => Commits(server, tree) is [.., string last] ? server.Changes($"{tree}@{last}", tree) : server.Changes("empty", tree);

    private static string? Commit(GefsServer server, string tree, string name)
    {
        if (Commits(server, tree).Contains(name))
        {
            return $"commit '{name}' exists";
        }

        server.Snap(tree, $"{tree}@{name}", false);
        server.Sync();
        return null;
    }

    private static async Task<string?> RollbackAsync(GefsServer server, string tree, string name)
    {
        if (!Commits(server, tree).Contains(name))
        {
            return $"no commit '{name}'";
        }

        if (Changes(server, tree).Count != 0)
        {
            Commit(server, tree, Next(server, tree));
        }

        await server.Rollback(tree, $"{tree}@{name}");
        server.Sync();
        return null;
    }

    // The number after the highest a commit of the tree is named by.
    private static string Next(GefsServer server, string tree)
        => (Commits(server, tree).Where(n => n.All(char.IsAsciiDigit) && n.Length < 10).Select(int.Parse).DefaultIfEmpty(0).Max() + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static Qid Mkqid(long id, int file) => new(file == Qdir ? QidType.QTDIR : QidType.QTFILE, 0, (ulong)((id << 4) | (uint)file));

    // The trees whose snapshots these are: every mutable label.
    private List<string> Trees() => [.. server.Labels().Where(l => l.Mutable).Select(l => l.Name).Order(StringComparer.Ordinal)];

    private long Id(string tree)
    {
        lock (ids)
        {
            if (!ids.TryGetValue(tree, out long id))
            {
                id = ids.Count + 1;
                ids[tree] = id;
                names[id] = tree;
            }

            return id;
        }
    }

    private string Name(Qid qid)
    {
        lock (ids)
        {
            return names[(long)qid.Path >> 4];
        }
    }

    private Stat Fillstat(string name, Qid qid, uint mode)
    {
        uint now = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new Stat(0, 0, 0, qid, mode, now, now, 0, name, owner(), owner(), owner());
    }

    private Stat StatOf(Qid qid)
    {
        long path = (long)qid.Path;
        if (path == Qroot)
        {
            return Fillstat("/", qid, Dmdir | 0b101_101_101);
        }

        return (path & 0xf) switch
        {
            Qdir => Fillstat(Name(qid), qid, Dmdir | 0b101_101_101),
            Qctl => Fillstat("ctl", qid, 0b010_000_000),
            Qlog => Fillstat("log", qid, 0b100_100_100),
            _ => Fillstat("changes", qid, 0b100_100_100),
        };
    }

    private async Task AttachAsync(Req r)
    {
        if (((Tattach)r.Ifcall).Aname.Length != 0)
        {
            await Srv.RespondAsync(r, "unknown mount spec");
            return;
        }

        r.Fid!.Qid = new Qid(QidType.QTDIR, 0, Qroot);
        r.Qid = r.Fid.Qid;
        await Srv.RespondAsync(r, null);
    }

    private string? Walk1(Fid fid, string name)
    {
        long path = (long)fid.Qid.Path;
        if (path == Qroot)
        {
            if (name == "..")
            {
                return null;
            }

            if (!Trees().Contains(name))
            {
                return "file does not exist";
            }

            fid.Qid = Mkqid(Id(name), Qdir);
            return null;
        }

        if (name == "..")
        {
            fid.Qid = new Qid(QidType.QTDIR, 0, Qroot);
            return null;
        }

        int i = Array.IndexOf(Files, name);
        if (i < 0)
        {
            return "file does not exist";
        }

        fid.Qid = Mkqid(path >> 4, Qctl + i);
        return null;
    }

    private async Task StatAsync(Req r)
    {
        r.D = StatOf(r.Fid!.Qid);
        await Srv.RespondAsync(r, null);
    }

    // A file opened as its mode allows; log and changes are read as they are when opened.
    private async Task OpenAsync(Req r)
    {
        long path = (long)r.Fid!.Qid.Path;
        byte mode = (byte)(((Topen)r.Ifcall).Mode & 3);
        int file = path == Qroot ? Qdir : (int)(path & 0xf);
        bool writes = mode is NinePConstants.OWRITE or NinePConstants.ORDWR;
        bool reads = mode is NinePConstants.OREAD or NinePConstants.ORDWR or NinePConstants.OEXEC;
        if ((file == Qctl && reads) || (file != Qctl && writes))
        {
            await Srv.RespondAsync(r, "permission denied");
            return;
        }

        if (file is Qlog or Qchanges)
        {
            try
            {
                string tree = Name(r.Fid.Qid);
                IEnumerable<string> lines = file == Qlog ? Commits(server, tree) : Changes(server, tree);
                r.Fid.Aux = Encoding.UTF8.GetBytes(string.Concat(lines.Select(l => l + "\n")));
            }
            catch (GefsException error)
            {
                await Srv.RespondAsync(r, error.Message);
                return;
            }
        }

        await Srv.RespondAsync(r, null);
    }

    private async Task ReadAsync(Req r)
    {
        long path = (long)r.Fid!.Qid.Path;
        if (path == Qroot)
        {
            List<Stat> trees = [.. Trees().Select(t => StatOf(Mkqid(Id(t), Qdir)))];
            Srv.Dirread(r, n => n < trees.Count ? trees[n] : null);
        }
        else if ((path & 0xf) == Qdir)
        {
            Srv.Dirread(r, n => n < Files.Length ? StatOf(Mkqid(path >> 4, Qctl + n)) : null);
        }
        else
        {
            byte[] text = (byte[])r.Fid.Aux!;
            int at = (int)Math.Min(r.Offset, (ulong)text.Length);
            r.Data = text[at..Math.Min(text.Length, at + (int)r.Count)];
        }

        await Srv.RespondAsync(r, null);
    }

    // One ctl write at a time, as each reads the commits the last one made.
    private async Task WriteAsync(Req r)
    {
        string tree = Name(r.Fid!.Qid);
        string? failed;
        await ctl.WaitAsync();
        try
        {
            failed = await CtlAsync(server, tree, Encoding.UTF8.GetString(r.Data));
        }
        finally
        {
            ctl.Release();
        }

        if (failed is null)
        {
            r.Rcount = r.Count;
        }

        await Srv.RespondAsync(r, failed);
    }
}
