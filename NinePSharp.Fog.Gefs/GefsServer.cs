using System.Diagnostics.CodeAnalysis;
using NinePSharp.Fog.Storage;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Gefs;

// main.c and fs.c's attach: a store's trees served by attach name, all through the store's one
// writer, committed every five seconds when changed, as gefs's task process syncs.
public sealed class GefsServer : IDisposable
{
    private static readonly TimeSpan SyncPeriod = TimeSpan.FromSeconds(5);

    // devmnt's mount numbers, one for each tree served, across every store in the process.
    private static int mounts;

    private readonly Device device;
    private readonly Store store;
    private readonly Func<string, string, bool> inGroup;
    private readonly TimeProvider clock;

    // getmount's mount list: each tree served, and how many fids hold it.
    private readonly Dictionary<string, Served> served = [];

    // Trees no fid holds any longer, unmounted once their changes are committed.
    private readonly HashSet<string> released = [];
    private readonly ITimer timer;

    // Held by the timer's commit, and by Dispose as it closes the device under it.
    private readonly Lock ticking = new();
    private bool closed;

    internal GefsServer(Device device, Store store, Func<string, string, bool> inGroup, TimeProvider clock)
    {
        this.device = device;
        this.store = store;
        this.inGroup = inGroup;
        this.clock = clock;
        timer = clock.CreateTimer(_ => Tick(), null, SyncPeriod, SyncPeriod);
    }

    // Why the store became read only, if a commit or a queued write failed.
    public Exception? Failure => store.Failure;

    // A new store in a file of the given size, its root owned by owner.
    [SuppressMessage("Reliability", "CA2000", Justification = "BlockDeviceAdapter owns the file device and GefsServer disposes the adapter")]
    public static GefsServer Create(string path, long blocks, int arenas, string owner, Func<string, string, bool> inGroup, TimeProvider clock)
    {
        var file = new BlockDeviceAdapter(FileBlockDevice.Create(path, blocks, Format.BlockSize));
        return new GefsServer(file, Store.Ream(file, arenas, owner, clock), inGroup, clock);
    }

    // A file that is not a store is let go of as the open fails.
    [SuppressMessage("Reliability", "CA2000", Justification = "BlockDeviceAdapter owns the file device and GefsServer disposes the adapter")]
    public static GefsServer Open(string path, Func<string, string, bool> inGroup, TimeProvider clock)
    {
        var file = new BlockDeviceAdapter(FileBlockDevice.Open(path, Format.BlockSize));
        try
        {
            return new GefsServer(file, Store.Open(file), inGroup, clock);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    // gefs -r: a store reamed on a device, its root owned by owner, served once reamed.
    public static GefsServer Ream(Device device, string owner, Func<string, string, bool> inGroup, TimeProvider clock)
        => new(device, Store.Ream(device, Arenas(device.Size / Format.BlockSize), owner, clock), inGroup, clock);

    // loadfs: the store a device holds; one that holds none is refused.
    public static GefsServer Load(Device device, Func<string, string, bool> inGroup, TimeProvider clock)
        => new(device, Store.Open(device), inGroup, clock);

    // ream.c: an arena for each 4 TiB of the device, and no fewer than 8 or more than 32.
    public static int Arenas(long blocks)
    {
        const long Span = 4L << 40;
        return (int)Math.Clamp(((blocks * Format.BlockSize) + Span - 1) / Span, 8, 32);
    }

    // fsattach: a leading % dropped, and no name meaning main. Dump is reserved, so never a label.
    // The user must be one the table has; a name starting with % gives the permit, to adm's members.
    public GefsFs Attach(string aname, string user) => Permit(Mount(aname, user), aname, user);

    // The tree an attach names, for a user the table has, before any authentication is checked:
    // getmount, one reference to the tree for the fid it is attached to, which Release gives back.
    public GefsFs Mount(string aname, string user)
    {
        string label = aname.StartsWith('%') ? aname[1..] : aname;
        GefsFs fs = Hold(label.Length == 0 ? "main" : label);
        if (!HasUser(user))
        {
            Release(fs);
            throw new GefsException("user does not exist");
        }

        return fs;
    }

    // A rollback of a mutable tree to a snapshot: the tree becomes a new fork of it, refused while
    // any file of the tree is open. What the tree held stays only while another label keeps it.
    public Task Rollback(string label, string snap) => store.Writer.Run(() =>
    {
        if (served.TryGetValue(label, out Served? s))
        {
            s.Fs.Swap(() => store.Retarget(label, snap));
        }
        else
        {
            store.Retarget(label, snap);
            store.Unmount(label);
        }
    });

    // What differs between two trees, from the first to the second: a line for each file added
    // (a), deleted (d) or changed (m), by its path, in order; a directory added or deleted brings
    // what it holds with it.
    public IReadOnlyList<string> Changes(string from, string to)
    {
        GefsFs a = Hold(from);
        try
        {
            GefsFs b = Hold(to);
            try
            {
                var lines = new List<string>();
                Compare(a, a.Root, b, b.Root, string.Empty, lines);
                return lines;
            }
            finally
            {
                Release(b);
            }
        }
        finally
        {
            Release(a);
        }
    }

    // dupfid's ainc of the mount: another fid holds the tree.
    public void Retain(GefsFs fs)
    {
        lock (store.Gate)
        {
            served[fs.Label].Refs++;
        }
    }

    // clunkmount: a fid no longer holds the tree; with the last, the tree leaves the mount list,
    // and is unmounted from the store once what was changed in it is committed.
    public void Release(GefsFs fs)
    {
        lock (store.Gate)
        {
            Served s = served[fs.Label];
            if (--s.Refs == 0)
            {
                served.Remove(fs.Label);
                released.Add(fs.Label);
            }
        }
    }

    // snap -d: a snapshot deleted, and the space only it held reclaimed; refused while a fid holds
    // its tree, as gefs refuses a mounted one. A tree no fid holds is committed and unmounted first.
    public void Delete(string label)
    {
        lock (store.Gate)
        {
            if (served.ContainsKey(label))
            {
                // Stryker disable once Statement : a served tree is mounted, and the store refuses that in the same words
                throw new GefsException("snap -- is currently mounted");
            }
        }

        if (Unmounting(label))
        {
            store.Commit();
            Unmount();
        }

        lock (store.Gate)
        {
            store.Delete(label);
        }
    }

    // The permit for an attach whose name starts with %: refused to a user not in adm.
    public GefsFs Permit(GefsFs fs, string aname, string user)
    {
        if (!aname.StartsWith('%'))
        {
            return fs;
        }

        return inGroup(user, "adm") ? fs.Permitted() : throw new GefsException("permission denied");
    }

    // The console's snap: a new name for the snapshot a label names, or with mutable a tree forked
    // from it.
    public void Snap(string label, string name, bool mutable)
    {
        lock (store.Gate)
        {
            store.Tag(label, name, mutable);
        }
    }

    // The console's snap -l: each label, whether its tree is mutable, and the generation of the
    // snapshot it names, which a later snapshot's is above.
    public IReadOnlyList<(string Name, bool Mutable, long Gen)> Labels()
    {
        lock (store.Gate)
        {
            return store.Labels();
        }
    }

    // A commit now, as the console's sync asks. The commit takes the writer's lock itself, and
    // releases it while it waits for the device.
    public void Sync() => store.Commit();

    // Disposing the timer does not wait for a tick that has begun, nor stop one about to: the first
    // finishes before the device is closed, and the second finds the server closed.
    public void Dispose()
    {
        timer.Dispose();
        lock (ticking)
        {
            closed = true;
            if (Changed())
            {
                store.Commit();
            }

            (device as IDisposable)?.Dispose();
        }
    }

    // name2user: a user is in the group of its own name only if the table has it, as ingroup finds u == g.
    internal bool HasUser(string user) => inGroup(user, user);

    // aincv(&fs->nextqid, 1): a qid for an auth file, from the store's count.
    internal Task<long> NewQidAsync() => store.Writer.Run(store.NewQid);

    private static void Compare(GefsFs a, ResourceHandle? ad, GefsFs b, ResourceHandle? bd, string path, List<string> lines)
    {
        Dictionary<string, Dir> old = ad is null ? [] : a.Entries(ad, null).ToDictionary(e => e.Dir.Name, e => e.Dir, StringComparer.Ordinal);
        Dictionary<string, Dir> now = bd is null ? [] : b.Entries(bd, null).ToDictionary(e => e.Dir.Name, e => e.Dir, StringComparer.Ordinal);
        foreach (string name in old.Keys.Union(now.Keys).Order(StringComparer.Ordinal))
        {
            string at = $"{path}/{name}";
            old.TryGetValue(name, out Dir? o);
            now.TryGetValue(name, out Dir? n);
            bool od = o is not null && IsDirectory(o), nd = n is not null && IsDirectory(n);
            if (o is not null && n is not null && od == nd)
            {
                if (od)
                {
                    Compare(a, a.HandleOf(o), b, b.HandleOf(n), at, lines);
                }
                else if (o.Qid != n.Qid || o.Length != n.Length || o.Mtime != n.Mtime)
                {
                    lines.Add($"m {at}");
                }

                continue;
            }

            if (o is not null)
            {
                lines.Add($"d {at}");
                if (od)
                {
                    Compare(a, a.HandleOf(o), b, null, at, lines);
                }
            }

            if (n is not null)
            {
                lines.Add($"a {at}");
                if (nd)
                {
                    Compare(a, null, b, b.HandleOf(n), at, lines);
                }
            }
        }
    }

    private static bool IsDirectory(Dir d) => (d.Mode & 0x80000000) != 0;

    // getmount: the tree a label names, held for one fid until Release.
    private GefsFs Hold(string label)
    {
        GefsFs fs;
        lock (store.Gate)
        {
            if (served.TryGetValue(label, out Served? s))
            {
                fs = s.Fs;
                s.Refs++;
            }
            else
            {
                if (store.FindLabel(label) is null)
                {
                    throw new GefsException("attach -- bad specifier");
                }

                fs = new GefsFs(store, label, $"#M{Interlocked.Increment(ref mounts)}", inGroup, clock);
                served[label] = new Served(fs);
                released.Remove(label);
            }
        }

        return fs;
    }

    // A failed commit leaves the store read only, holding why, and the next tick finds it so.
    private void Tick()
    {
        lock (ticking)
        {
            if (closed)
            {
                return;
            }

            if (Changed())
            {
                try
                {
                    store.Commit();
                }
                catch (Exception failed) when (failed is GefsException or IOException)
                {
                    // The store keeps why, and takes no more changes.
                }
            }

            Unmount();
        }
    }

    private bool Unmounting(string label)
    {
        lock (store.Gate)
        {
            return released.Contains(label);
        }
    }

    // The released trees whose changes are committed, unmounted; a tree still holding changes
    // waits for the next commit.
    private void Unmount()
    {
        lock (store.Gate)
        {
            foreach (string label in released.ToArray())
            {
                try
                {
                    store.Unmount(label);
                    released.Remove(label);
                }
                catch (GefsException)
                {
                    // Its changes are not committed yet.
                }
            }
        }
    }

    private bool Changed()
    {
        lock (store.Gate)
        {
            return store.Changed && !store.Broken;
        }
    }

    // A tree served, and the fids that hold it.
    private sealed class Served(GefsFs fs)
    {
        public GefsFs Fs => fs;

        public int Refs { get; set; } = 1;
    }
}
