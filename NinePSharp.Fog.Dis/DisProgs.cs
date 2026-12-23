using System.Globalization;
using System.Text;
using DisVM;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Dis;

// The Progs of one run and Inferno's prog device over them (fog-v1-profiles/Dis.md, "The prog
// device"), which the run's process puts behind #p: a directory for each running Prog, numbered
// by its id, holding ctl, which takes kill and killgrp, and wait, from which each read gives the
// end of one Prog spawned by it after the open, or of itself, as devprog's Qwait gives them. The
// run is the first Prog's spawner: the first Prog's environment is the process's own.
internal sealed class DisProgs(Process process) : IDisProgHost, IResourceDataOperations
{
    // devprog's Qctl and Qwait, at the low bits of a Prog's paths.
    private const ulong Ctl = 1;
    private const ulong Wait = 2;
    private const uint Directory = (uint)NinePConstants.FileMode9P.DMDIR | 0b101_101_101;
    private const string BadControl = "unknown control message";
    private static int runs;
    private readonly Dictionary<int, DisProg> live = [];
    private readonly Dictionary<string, DisWait> waits = new(StringComparer.Ordinal);
    private readonly List<DisEnvironment> made = [];
    private readonly string provider = $"dis-prog-{Interlocked.Increment(ref runs).ToString(CultureInfo.InvariantCulture)}";

    public ResourceHandle Root => new(new ResourceIdentity(provider, "#p", 0), QidType.QTDIR);

    public DisVm? Vm { get; set; }

    // The lock every Prog's queues change under.
    public object Gate => live;

    public object Share(int id)
    {
        var first = new DisProg(this, id, id, new DisEnvironment(process, made: false), null);
        Add(first);
        return first;
    }

    public void Ended(string module, string status)
    {
        // The run itself is held by no Prog.
    }

    // An environment pctl made, for the run's end to end.
    public void Made(DisEnvironment environment)
    {
        lock (made)
        {
            made.Add(environment);
        }
    }

    // The process's own environment and every one pctl made that has not ended.
    public IReadOnlyList<Process> Environments()
    {
        lock (made)
        {
            return [process, .. made.Select(environment => environment.Process).Where(environment => !environment.Ended)];
        }
    }

    // The run's end: every environment it made is ended, and every wait open reads its end.
    public async Task EndAsync()
    {
        DisEnvironment[] left;
        lock (made)
        {
            left = [.. made];
        }

        // Together, as one may wait on a descriptor another holds.
        await Task.WhenAll(left.Select(environment => environment.EndAsync()));

        lock (live)
        {
            foreach (DisWait wait in waits.Values)
            {
                wait.Close();
            }
        }
    }

    public void Add(DisProg prog)
    {
        lock (live)
        {
            live[prog.Id] = prog;
        }
    }

    // progexit's tellsomeone: the end is told to the Prog's own wait and its spawner's, as
    // "pid \"module\":status".
    public void Remove(DisProg prog, string module, string status)
    {
        string message = string.Create(CultureInfo.InvariantCulture, $"{prog.Id} \"{module}\":{status}");
        lock (live)
        {
            live.Remove(prog.Id);
            prog.ChildQueue?.Post(message);
            prog.WaitQueue?.Post(message);
        }
    }

    public ValueTask<ResourceHandle?> WalkAsync(ResourceHandle directory, string name, CancellationToken cancellationToken)
    {
        ResourceHandle? found = null;
        ulong path = directory.Identity.Path;
        if (path == 0)
        {
            if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && id.ToString(CultureInfo.InvariantCulture) == name && Live(id) is not null)
            {
                found = Handle((ulong)id << 2, QidType.QTDIR);
            }
        }
        else if ((path & 3) == 0)
        {
            found = name switch
            {
                "ctl" => Handle(path | Ctl, QidType.QTFILE),
                "wait" => Handle(path | Wait, QidType.QTFILE),
                _ => null,
            };
        }

        return ValueTask.FromResult(found);
    }

    public ValueTask<IReadOnlyList<ResourceDirectoryEntry>> ReadDirectoryAsync(ResourceHandle directory, CancellationToken cancellationToken)
    {
        IReadOnlyList<ResourceDirectoryEntry> entries;
        if (directory.Identity.Path == 0)
        {
            int[] ids;
            lock (live)
            {
                ids = [.. live.Keys.Order()];
            }

            entries = [.. ids.Select(id => new ResourceDirectoryEntry(id.ToString(CultureInfo.InvariantCulture), Handle((ulong)id << 2, QidType.QTDIR)))];
        }
        else
        {
            entries = [new("ctl", Handle(directory.Identity.Path | Ctl, QidType.QTFILE)), new("wait", Handle(directory.Identity.Path | Wait, QidType.QTFILE))];
        }

        return ValueTask.FromResult(entries);
    }

    public ValueTask<ResourceStat> StatAsync(ResourceHandle resource, CancellationToken cancellationToken)
    {
        ulong path = resource.Identity.Path;
        if (path == 0)
        {
            return ValueTask.FromResult(new ResourceStat(resource, "#p", Directory, 0, 0, 0, process.User, process.User, process.User));
        }

        Prog(resource);
        (string name, uint mode) = (path & 3) switch
        {
            0 => ((path >> 2).ToString(CultureInfo.InvariantCulture), Directory),
            Ctl => ("ctl", 0b010_000_000u),
            _ => ("wait", 0b100_000_000u),
        };
        return ValueTask.FromResult(new ResourceStat(resource, name, mode, 0, 0, 0, process.User, process.User, process.User));
    }

    // progopen: ctl only for writing, wait only for reading; opening wait gives the Prog a new
    // queue for the ends of the Progs it spawns afterwards, as o->childq = c->aux.
    public ValueTask<ResourceOpenHandle> OpenAsync(ResourceHandle resource, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
    {
        string handle = $"{context.OperationId.SessionId}/{context.OperationId.Sequence}";
        ulong path = resource.Identity.Path;
        if (path == 0)
        {
            return ValueTask.FromResult(new ResourceOpenHandle(resource, handle, mode, 0));
        }

        DisProg prog = Prog(resource);
        int access = mode & 3;
        switch (path & 3)
        {
            case 0:
                break;
            case Ctl when access == NinePConstants.OWRITE:
                break;
            case Wait when access == NinePConstants.OREAD:
                var wait = new DisWait();
                lock (live)
                {
                    waits[handle] = wait;
                    prog.ChildQueue = wait;
                }

                break;
            default:
                throw new IOException(Errors.Permission);
        }

        return ValueTask.FromResult(new ResourceOpenHandle(resource, handle, mode, 0));
    }

    public async ValueTask<ReadOnlyMemory<byte>> ReadAsync(ResourceOpenHandle openHandle, ulong offset, uint count, CancellationToken cancellationToken)
    {
        DisWait? wait;
        lock (live)
        {
            waits.TryGetValue(openHandle.HandleId, out wait);
        }

        if (wait is null)
        {
            throw new IOException(Errors.Permission);
        }

        string? message = await wait.ReadAsync(cancellationToken);
        byte[] bytes = message is null ? [] : Encoding.UTF8.GetBytes(message);
        return bytes.AsMemory(0, (int)Math.Min(count, (uint)bytes.Length));
    }

    // progctl: kill ends the Prog, killgrp every Prog of its group.
    public ValueTask<uint> WriteAsync(ResourceOpenHandle openHandle, ulong offset, ReadOnlyMemory<byte> data, ResourceOperationContext context, CancellationToken cancellationToken)
    {
        DisProg prog = Prog(openHandle.Resource);
        string[] words = Encoding.UTF8.GetString(data.Span).Split((char[])[' ', '\t', '\n'], StringSplitOptions.RemoveEmptyEntries);
        switch (words)
        {
            case ["kill"]:
                Vm?.KillProg(prog.Id);
                break;
            case ["killgrp"]:
                Vm?.KillProgGroup(prog.Group);
                break;
            default:
                throw new IOException(BadControl);
        }

        return ValueTask.FromResult((uint)data.Length);
    }

    // progclose: the queue is no Prog's any longer.
    public ValueTask ClunkAsync(ResourceOpenHandle openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
    {
        lock (live)
        {
            if (waits.Remove(openHandle.HandleId, out DisWait? wait))
            {
                foreach (DisProg prog in live.Values)
                {
                    if (prog.ChildQueue == wait)
                    {
                        prog.ChildQueue = null;
                    }

                    if (prog.WaitQueue == wait)
                    {
                        prog.WaitQueue = null;
                    }
                }

                wait.Close();
            }
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<ResourceHandle> CreateAsync(ResourceHandle directory, string name, bool directoryEntry, CancellationToken cancellationToken)
        => throw new IOException(Errors.Permission);

    public ValueTask<ResourceOpenHandle> CreateAndOpenAsync(ResourceHandle directory, string name, uint permissions, byte mode, ResourceOperationContext context, CancellationToken cancellationToken)
        => throw new IOException(Errors.Permission);

    public ValueTask RemoveAsync(ResourceHandle resource, ResourceOpenHandle? openHandle, ResourceOperationContext context, CancellationToken cancellationToken)
        => throw new IOException(Errors.Permission);

    private DisProg? Live(int id)
    {
        lock (live)
        {
            return live.GetValueOrDefault(id);
        }
    }

    // A Prog's file, of a Prog that has ended, is gone, as progpid finds no Prog.
    private DisProg Prog(ResourceHandle resource)
        => Live((int)(resource.Identity.Path >> 2)) ?? throw new IOException(Errors.NotExist);

    private ResourceHandle Handle(ulong path, QidType type) => new(new ResourceIdentity(provider, "#p", path), type);
}
