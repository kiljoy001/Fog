# Fog's silo host

`FogSiloHost.Build` makes one machine's Orleans silo, and `UseFogSilo` does the same to a silo
the machine builds itself. The silo joins the cluster by the membership table on the data node
(`NinePSharp.Fog.Membership`), keeps its grains' state there, and runs programs as process
grains (`FogProcessGrain`), a Dis image and a WASM one alike: each has a pid, a namespace,
descriptors, notes and a parent that waits for it, on whichever silo it is placed.

```csharp
await machine.MountStreamAsync(await ConnectToDataNodeAsync(), "/n", MountFlags.Replace | MountFlags.Create, "main");
using IHost silo = FogSiloHost.Build(new FogSiloSettings(
    options, admissions, new IPEndPoint(address, 11111), 30000, machine, "/n/cluster"));
await silo.RunAsync();
```

`machine` is a process of the machine's own kernel. Mounting the data node in its namespace,
and authenticating to it, is the machine's boot's work.

## On the data node

- `/n/cluster/member.*`: the membership table and its lock.
- `/n/cluster/grains/{state}/{grain}/`: a grain's state (`FogGrainStorage`), in two slots
  written in turn and sealed as the table's are, beside a lock of its own. A record's number is
  its etag: a write from an activation left behind is refused. If both slots are damaged the
  read fails, rather than the grain beginning again as if it had no state.

The table and the grains are reached by separate environments of the machine's process, on the
one mount, so a slow save of a grain does not hold up the table.

## /tmp

A process grain puts the image it is given in its namespace's `/tmp` while the loader reads it,
and then removes it. `FogRam.Root(name)` is a ramfs to mount there, served by a grain. Its
files are held in memory, on one silo, and are lost with it.

## A WASM program's helper

Each WASM program runs in a host process of its own, `fog-wasm-helper`, so that a kill can end
it. The silo refuses to be built without it, and ends the helpers it started when it stops.

## When a machine is lost

Its processes are not started again. Each is marked failed with `sys: silo lost`, and its
parent's wait returns that. What the grains had saved is read from the data node by the silo
that next activates them.

## Not done

- There is no executable: a machine's own program builds the host.
- Nothing here spawns the first process or builds its namespace; the caller does.
- The silos talk on Orleans' own tcp transport.
