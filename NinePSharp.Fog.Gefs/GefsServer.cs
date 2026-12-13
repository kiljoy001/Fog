using System.Diagnostics.CodeAnalysis;
using NinePSharp.Fog.Storage;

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
    private readonly Dictionary<string, GefsFs> served = [];
    private readonly ITimer timer;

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

    // ream.c: an arena for each 4 TiB of the device, and no fewer than 8 or more than 32.
    public static int Arenas(long blocks)
    {
        const long Span = 4L << 40;
        return (int)Math.Clamp(((blocks * Format.BlockSize) + Span - 1) / Span, 8, 32);
    }

    // fsattach: a leading % dropped, and no name meaning main. Dump is reserved, so never a label.
    // The user must be one the table has; a name starting with % gives the permit, to adm's members.
    public GefsFs Attach(string aname, string user) => Permit(Mount(aname, user), aname, user);

    // The tree an attach names, for a user the table has, before any authentication is checked.
    public GefsFs Mount(string aname, string user)
    {
        string label = aname.StartsWith('%') ? aname[1..] : aname;
        label = label.Length == 0 ? "main" : label;
        GefsFs fs;
        lock (store.Gate)
        {
            if (!served.TryGetValue(label, out fs!))
            {
                if (store.FindLabel(label) is null)
                {
                    throw new GefsException("attach -- bad specifier");
                }

                fs = new GefsFs(store, label, $"#M{Interlocked.Increment(ref mounts)}", inGroup, clock);
                served[label] = fs;
            }
        }

        return HasUser(user) ? fs : throw new GefsException("user does not exist");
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

    // A commit now, as the console's sync asks. The commit takes the writer's lock itself, and
    // releases it while it waits for the device.
    public void Sync() => store.Commit();

    public void Dispose()
    {
        timer.Dispose();
        if (Changed())
        {
            store.Commit();
        }

        (device as IDisposable)?.Dispose();
    }

    // name2user: a user is in the group of its own name only if the table has it, as ingroup finds u == g.
    internal bool HasUser(string user) => inGroup(user, user);

    // aincv(&fs->nextqid, 1): a qid for an auth file, from the store's count.
    internal Task<long> NewQidAsync() => store.Writer.Run(store.NewQid);

    // A failed commit leaves the store read only, holding why, and the next tick finds it so.
    private void Tick()
    {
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
    }

    private bool Changed()
    {
        lock (store.Gate)
        {
            return store.Changed && !store.Broken;
        }
    }
}
