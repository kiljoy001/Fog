# fog-dis-v1: Dis programs as Fog processes

Status: proposed. Nothing here is implemented yet; the executable scenarios are in
[Dis.feature](Dis.feature). This profile replaces WASM as Fog's primary workload target. The
WASM profile ([Wasm.md](Wasm.md)) and its projects stay as they are and get no further work.

Fog runs Dis modules, the bytecode of Inferno's Limbo, the way Inferno's emu runs them: the VM
runs the bytecode and the kernel underneath supplies `$Sys`. In Inferno the VM (libinterp) knows
nothing of files, namespaces or descriptors; `sysmod` lives in emu, the kernel, and each Sys
function is a thin call into the kernel's own `kopen`, `kread`, `kbind` and so on. Fog is that
kernel. A Dis program in Fog reaches the Fog kernel directly, with nothing between them: its
namespace, mount driver, descriptors, devices, environment, users, `/srv` and `/net` are the
kernel's own.

Fog stays as close to Inferno's behaviour as it can without carrying purgatorio's source. Where
this profile says "as Inferno", the reference is the source pinned below, not a description of it.

## Sources

| What | Pinned at |
| --- | --- |
| Sys interface | purgatorio `module/sys.m` |
| Sys implementation | purgatorio `emu/port/inferno.c` (`Sys_*`), `emu/port/dat.h` (`Osenv`) |
| Prog creation and `spawn` | purgatorio `libinterp/` (`newprog`, `spawn`) |
| Dis image | purgatorio `include/isa.h` (`XMAGIC`, `SMAGIC`), disvm-sharp `FORMAT.md` |
| VM | disvm-sharp (`DisVM`), as a package reference; Fog carries no copy of it |

## A program is a process

Each exec of a Dis module is one Fog kernel process (`NinePSharp.Fog.Kernel.Process`). Installing
a program drops its `.dis` file in the namespace, conventionally `/bin/{name}` or `/dis/{name}.dis`;
running it is an ordinary rfork followed by exec of that path. Exec recognises Dis by its magic
word, as it recognises `#!` scripts, managed programs and WASM:

| First bytes | Magic | Form |
| --- | --- | --- |
| `c0 0c 80 30` | `XMAGIC` (819248) | module |
| `c0 0e 17 22` | `SMAGIC` (923426) | signed module |

Fog runs both Inferno's 32-bit Dis and purgatorio-64's 64-bit Dis. exec reads a module's word size
from its image, as disvm-sharp's `DisModule.DetectWordSize` gives it, and runs the module in a VM of
that size: a 32-bit module's words, `Sys->Dir` and arrays are its own, and are not read as 64-bit's.
The magic word does not tell the word size. The choice is made once, in the loader, and the VM takes
its word size from the module it is given.

A module the loader cannot read fails exec with "exec header invalid" before anything of the
process changes, as every Fog loader does. A signed module's signature is read and not checked,
as Inferno does when the kernel holds no signer keys; checking it is out of scope for v1.

The loader calls the module's `init`, as Inferno's sh runs a `Command`:

```
init: fn(ctxt: ref Draw->Context, argv: list of string);
```

`ctxt` is nil: Fog has no Inferno `Draw->Context` (see Display below); `argv` is exec's argv. The process ends when its first Prog
returns from `init` and every Prog it spawned has ended, or when it is killed. A module with no
`init` of that type fails exec.

Exit status follows Inferno's convention: a command fails by raising `"fail:reason"`, and sh takes
the reason as its status. An uncaught `fail:reason` in the first Prog ends the process with
status `reason`; any other uncaught exception ends it with the exception's text; returning from
`init` ends it with an empty status. A Fog parent waiting on the process receives that status in
its Waitmsg. When every Prog left is blocked on a channel and nothing can wake one, no kernel
call or sleep pending, the process ends with disvm-sharp's deadlock error as its status, where
Inferno's Progs would wait for ever.

## Progs are threads of the process

A Dis program is one Fog process however many Progs it runs, as an Inferno program is one
program however many Progs it spawns. `spawn` creates a Prog inside the process; it is not a
Fog process, does not appear in Fog's process table and is not rforked.

Each Prog has its own environment, Inferno's `Osenv`. In Fog an `Osenv` is:

| Inferno `Osenv` | Fog |
| --- | --- |
| `pgrp`: namespace, dot and slash | the namespace group, root and current directory of a `VProcess` |
| `fgrp`: file descriptors | the descriptor group of that `VProcess` |
| `egrp`: environment | an environment group (`RamFs`) |
| `user` | the process's user |
| `syserrstr`, `errstr` | the Prog's error string |

`spawn` gives the new Prog the spawning Prog's groups, shared, as Inferno's `newprog` takes a
reference to each. `pctl` then changes only the calling Prog's environment, as `Sys_pctl` does:

| `pctl` flag | Effect on the calling Prog |
| --- | --- |
| `NEWFD` | a new descriptor group holding only the descriptors in `movefd` |
| `FORKFD` | a copy of the descriptor group, without the descriptors in `movefd` |
| `NEWNS` | a new namespace whose root is the current directory |
| `FORKNS` | a copy of the namespace |
| `NEWENV` | an empty environment group |
| `FORKENV` | a copy of the environment group |
| `NEWPGRP` | a new Prog group, the unit a group kill ends |
| `NODEVS` | `#` names can no longer be attached in this namespace |

`NEWFD` takes precedence over `FORKFD`, `NEWNS` over `FORKNS` and `NEWENV` over `FORKENV`, as in
`Sys_pctl`. `pctl` returns the Prog's id.

Prog ids come from the kernel's id space (`ReserveId`), so a Prog id never equals a Fog process
id or another Prog's id while both exist.

## Sys is the kernel

Fog provides `$Sys` itself, built on the calling Prog's environment. Every function has the
signature `sys.m` gives it, so a module linked against Inferno's `sys.m` loads unchanged. A Sys
function that waits for the kernel parks only the calling Prog; every other Prog keeps running,
as Inferno's `release()` and `acquire()` around a kernel call allow.

| Sys | Fog |
| --- | --- |
| `open`, `create`, `read`, `readn`, `pread`, `write`, `pwrite`, `seek`, `dup`, `fildes`, `fd2path`, `iounit` | the kernel's descriptor calls on the Prog's descriptor group |
| `stat`, `fstat`, `wstat`, `fwstat`, `dirread`, `remove`, `chdir` | the kernel's file calls in the Prog's namespace |
| `bind`, `mount`, `unmount`, `fauth` | the kernel's namespace and mount driver |
| `fversion` | a failing stub until a later slice: it sets the kernel's "not supported" error and returns `(-1, nil)`, never succeeding silently |
| `pipe` | the kernel's pipe device |
| `dial`, `announce`, `listen` | `/net` in the Prog's namespace, as Plan 9's dial does, below |
| `sleep`, `millisec` | the kernel's clock; a sleep parks the Prog and millisec reads the milliseconds since boot |
| `print`, `fprint`, `sprint`, `aprint`, `werrstr` | formatting in the VM; output written to descriptor 1 or the given FD |
| `pctl` | the Prog's environment, as above |
| `stream` | `Sys_stream`'s copy loop between two descriptors: reads gathered into writes of the buffer's size, ended by a short write, a failed read or the end of the source |
| `export` | the calling Prog's namespace served as 9P on the given descriptor, by an environment of its own as below |
| `byte2char`, `char2byte`, `utfbytes`, `tokenize` | pure functions in the VM |
| `file2chan` | a later slice; until then it is unbound, so a module importing it fails to load, never succeeding silently |

A Sys function that fails returns what `sys.m` gives for failure (`-1`, nil or a tuple with
`-1`) and sets the Prog's error string to the kernel's error text, which `%r` formats, as in
Inferno. A Fog error string is the kernel's own wording, in Inferno's order: the kernel's
`file does not exist: '/tmp/g'` is the Prog's `'/tmp/g' file does not exist`, as Inferno names
the file first, so that Inferno's `sh`, whose `nonexistent()` reads the end of the error, creates
a file `>>` names and finds no command where it should. Text that names no file at its end is the
kernel's as it is. A load's error is in the same order.

Fog follows inferno.c's `Sys_*` closely. Where its kernel or the two Dis word sizes make a
difference, this profile says so:

- `dirread` is one `kdirread`: one kernel read of at most 2048 bytes of directory entries, and not
  a read to the end of the directory. It returns the entries that one read held, `0` at the end
  and `-1` on failure. A block that does not hold whole stat records fails with "bad directory
  format".
- `stat` and `fstat` zero the returned `Dir` on failure, as `zerodir` is, where inferno.c leaves
  whatever its return tuple held.
- `iounit` returns `0` for a descriptor that is not open, as `kiounit`'s comment says, and the
  error string is the kernel's for that descriptor.
- `millisec` is the whole milliseconds elapsed on the kernel's clock since it booted, truncated to
  `sys.m`'s `int`, as `osmillisec`'s `long` is; it never goes back.
- `sleep` of no time, or less, returns `0` without asking the kernel, as `Sys_sleep` makes no call
  for a period that is not positive.
- A call a note interrupts fails with the kernel's "interrupted" error text and the failure result
  of its `sys.m` signature; `Sys_sleep` instead raises the error out of the call. Fog reports an
  interrupt the same way as every other Sys failure.
- `fversion` is bound to a stub that fails as the table says until a later slice implements it on
  the mount driver.
- `dial`, `announce` and `listen` are 9front's `dial`, `announce` and `listen` over the calling
  Prog's `/net`, as `kdial`, `kannounce` and `klisten` are emu's over its own. `dial` gives `0`
  and a `Connection` holding the call's data, its ctl and its conversation's directory, a local
  address going to the connect as `connect dest local`. Emu's `connect` reads that local address as
  a port only; Fog's `/net` takes `[addr!]port`, as 9front's does, so a port alone means the same
  in both. `announce` and `listen` give the ctl and the directory with `dfd` nil, as Inferno's
  do, and a program that accepts a call opens the directory's `data`. `listen` reads only the `Connection`'s `dir`. A failure gives `-1` and both
  descriptors nil.
- `export` serves the calling Prog's namespace from the directory it names, as Inferno's `export`
  does: in an environment that shares the Prog's namespace and environment groups with a
  descriptor group holding only the transport, so the server holds nothing else the Prog had
  open. `EXPASYNC` returns at once; without it the call returns when the connection
  ends. A name that is not a directory fails with the kernel's "not a directory". The server
  serves until its transport hangs up or the run ends.
- `bind` and `mount` take Inferno's `MREADONLY` (purgatorio's own flag, 8): what is reached
  through the bound or mounted directory opens only to read, and is never created, removed or
  changed by `wstat` through it, with the kernel's "permission denied" for a file and "mounted
  directory forbids creation" for a create. A bind of what was itself reached read-only is
  read-only. `MCREATE` with `MREADONLY`, and a flag `sys.m` does not give, fail with "bad arg in
  system call", as `bindmount`'s `Ebadarg` does. Purgatorio checks a create only in the bound
  directory itself; Fog refuses one in a directory below it too.

A `ref FD` is closed when the Dis heap drops its last reference, as Inferno's FD destructor
closes it; a program that never calls close does not leak the descriptor past the reference. The
VM collects rather than counts, so the close comes when it next collects, and it collects before
it waits for the kernel; an FD that a parked call was given stays open until the call returns.
Until then the number stays taken: a program that drops an FD and opens or dups another at once
may be given a different number than Inferno gives, and a `fildes` made only to look at a
descriptor holds a number of its own until the next collection.

## Modules come from the namespace

`load` reads a module through the calling Prog's namespace, as Inferno's `load` uses `kopen`:
`load Bufio "/dis/lib/bufio.dis"` opens that path in the Prog's namespace. A path the Prog cannot
open makes `load` return nil and sets the error string. Built-in modules are named with `$`
(`$Sys`, `$Math`, ...): `$Sys` is Fog's; the others are the VM's own native modules, which need no
kernel.

* `load` opens the path for reading, as `readmod`'s `kopen(path, OREAD)` does: a module needs read
  permission, not execute, and the open, the reads and the close are the process's own kernel
  calls, so a namespace change (`bind`, `mount`, `unmount`) is seen by the next `load`.
* The silo host's disk is never read: a path that names a host file but nothing in the namespace
  fails as any missing file does.
* A module is read whole up to exec's image limit (`DisLoader.ImageLimit`); a longer file fails
  with `implausible length`, as `readmod` refuses one, so a file that never ends cannot hold the
  Prog or the silo's memory.
* A failure is the kernel's own error text, or the VM's when the bytes do not parse or link
  (disvm-sharp `docs/HOSTING.md` H7.3); `load` of a `$` name the VM does not have fails with
  `module not built-in` and asks the kernel nothing.
* Nothing is kept by path: every `load` reads the file again.

## Display: draw9 is a device

A Dis program draws by writing files, not by calling a VM module. Fog serves draw9, the display
protocol of Harvey's `draw9d` and `libdraw9`, as a device in the namespace, ported in disvm-sharp's
`Draw9` and `Draw9.NineP`:

| Path | Use |
| --- | --- |
| `/dev/draw/new` | open allocates a session; read returns `id 0 0 0 0 0 w h` |
| `/dev/draw/<id>/data` | draw9 batches; a batch split across writes is buffered |
| `/dev/draw/<id>/ctl`, `refresh`, `scene` | session control, refresh and scene records |
| `/dev/mouse`, `/dev/kbd` | blocking line devices for input |

A program reaches it only through `$Sys` (`open`, `read`, `write`), as Vaultfall does
(`dungeon_crawler/appl/cmd/vaultfall.b`), so the display is a name in the Prog's namespace like
any other. Binding another machine's `/dev/draw` (with `rimport`, `srv` or `mount`) puts the
program's display there; the same program draws through Fog's device, a browser's WebGPU target
or a Harvey display, unchanged. The device's target (the CPU reference or WebGPU) is the host's
choice and invisible to the program.

### Accelerated 3D

draw9 also carries 3D. A session's `scene` file takes text records (coordinates in integer
milli-units, so Limbo needs no float formatter), and the display end renders them on its GPU: in
a browser, a WebGPU renderer with depth, perspective, shadow maps, several lights and loaded
meshes. The program never touches the GPU and never sends pixels; it writes scene records, and
the renderer that owns the GPU draws them where the viewer is.

That makes 3D what draw made 2D in Plan 9: network transparent. A Limbo program can run on any
machine of the cluster and render on the viewer's GPU, because only scene records cross 9P. A
Fog application can therefore be a full accelerated 3D program, not only a text or 2D one.

The viewer runs no application code. A cluster application presents its data itself, as draw9
commands and scene records, and the viewer only executes them; it never receives the
application's data to interpret and render again locally. One generic viewer therefore serves
every application, and an application's display needs no frontend of its own: the program that
holds the data is the program that draws it, wherever in the cluster it runs.

Today's scene records are Vaultfall's (`kind`, `map`, `row`, `room`, `camera`, `light`: one
dungeon, town or trail scene, a map of at most 96 x 96, one camera, the game's light and mesh
set). For general applications Fog needs a general scene device, specified separately before
slice 9: resources as files and changes as records, as draw9 treats images:

| Resource | Content |
| --- | --- |
| mesh | vertex and index buffers, written once, referenced by id |
| texture | a draw9 image, so 2D drawing can texture 3D surfaces |
| material | shading parameters and textures |
| node | a mesh, a material and a transform, in a hierarchy |
| light, camera | as their names say; one camera per view |

Per frame a program writes only what changed: transforms, camera, lights. Vaultfall's records
become one client of the general device.

The device has two GPU targets behind the `Draw9Target` boundary, both executing the same
commands and records with the same results: WebGPU, for a viewer in a browser, and Vulkan, for a
native viewer on a Fog host with a display. The CPU reference target (`Draw9MemoryTarget`) stays
the oracle the two are tested against for 2D.

draw9 is not Plan 9's or Inferno's `devdraw` protocol. Fog does not provide Inferno's `$Draw`
module, `Draw->Context`, `wmlib` or Tk; Inferno programs built on them load but cannot draw.

## The prog device

The run's Progs are Inferno's prog device behind the process's `#p`: a directory for each running
Prog, named by its id, holding `ctl`, which takes `kill` and `killgrp`, and `wait`, from which each
read gives the end of one Prog that Prog spawned after the open, or its own, as `pid
"module":status`, as `devprog`'s `Qwait` gives them. A Prog that has ended has no directory.

## Kill and notes

Killing the Fog process ends every Prog in it at once, including Progs parked in a kernel call,
and closes their descriptors as any killed process's are: a Prog makes its calls in an
environment of its own, or loops making none, so a note waiting for a call of the process's would
wait for one that may never come. The process exits with the note. Inferno has no notes; a note
other than kill posted to a Dis process ends it the same way, as an uncaught exception of the
note's text ends a Prog, and the process exits with the note.

When a run ends, by its last Prog's end or by a note, the environments its Progs made end once
the process has let go its descriptors, so a descriptor it held open on a mount an `export` server
answers is closed while the server still answers; an environment's end interrupts every call still
waiting in it. Killing one Prog or one Prog group from outside the process needs `/prog` and is a
later slice; within it, the prog device's `ctl` does it.

## What disvm-sharp must provide

Fog uses disvm-sharp as the VM only. Fog needs these from it, and each is a change there before
the Fog slice that uses it:

1. **Async natives.** A native can park the current Prog on a task (`BlockCurrentOn`). Present.
2. **A per-Prog host slot**, which `spawn` passes from the spawning Prog to the new one, to hold
   the Prog's `Osenv`.
3. **A Prog id source** the host supplies, for the kernel's id space.
4. **A module source** the host supplies: `load` asks the host for a module's bytes by path and
   parks the Prog while the host reads them, in place of the VM's `ModuleRoot` directory. Present
   in 0.1.5 (`DisVm.ModuleSource`, HOSTING.md H7).
5. **External kill**: the host can end the VM, and every parked Prog, from outside.
6. **An FD finalizer**: the VM tells the host when a `ref FD` becomes unreachable.
7. **Public marshaling helpers** for native authors: strings, arrays, lists, tuples, `Sys->Dir`
   and the return slot, so Fog's Sys does not copy disvm-sharp's internals.
8. **Word-size detection**: `DisModule.DetectWordSize` reads a module's word size from its image,
   so exec runs 32-bit and 64-bit Dis as they are. Present in 0.1.3.

## What the Fog kernel must provide

The kernel's calls are made through a `Process`, which owns one `VProcess`. A Prog that has
changed its environment with `pctl` needs the same calls made against its own `VProcess` and
environment group while it stays part of the same process. The kernel therefore needs one change:
a syscall context that the process's calls and each Prog's calls share, made from a `VProcess`
that shares or copies the process's groups (`VProcessTable.Fork` with the shared or copied
modes), without creating a Fog process. `Process` keeps its public calls and makes them through
its own context.

## Slices

Each slice is spec, then failing tests, then implementation, and passes the repository's gates
before the next starts.

1. Exec recognises Dis and runs `init` with argv and the process's descriptors; exit status as
   above. Proof: Inferno's `echo.dis` and `cat.dis` from purgatorio run under rc. `$Sys` binds
   what they need: `fildes` (a new descriptor duplicating the one named, as `Sys_fildes` does),
   `open`, `read`, `write`, `print`, `fprint`, and the functions that need no kernel (`sprint`,
   `aprint`, `byte2char`, `char2byte`, `utfbytes`, `tokenize`, from disvm-sharp's
   `SysNative.AddPure`). A module importing any other Sys function fails to load, including one
   importing `fversion`, `export` or `file2chan`.
2. File, descriptor and namespace Sys functions on the process's own environment: `create`,
   `seek`, `readn`, `pread`, `pwrite`, `stat`, `fstat`, `wstat`, `fwstat`, `dirread`, `remove`,
   `chdir`, `fd2path`, `dup`, `bind`, `mount`, `unmount`, `iounit`, `pipe`, `fauth`, `werrstr`,
   `sleep`, `millisec`, and `fversion` as the failing stub above. `dial`, `announce`, `listen`,
   `stream`, `spawn` and `pctl`, kill, `export` and `file2chan` stay unbound. Proof: the
   slice 2 scenarios in [Dis.feature](Dis.feature), every fixture compiled by purgatorio's 32-bit
   `limbo` and purgatorio-64's 64-bit `limbo` and run in a VM of its own word size, with the
   kernel's own error texts.

   `load` reads through the process's namespace as "Modules come from the namespace" says,
   brought ahead of slice 4: until then the VM read the path a program gave from the silo host's
   disk, so a Dis program could run any module on the host and learn which host files exist.
   Proof: FOG_DIS_35, in both word sizes.
3. `spawn` and per-Prog environments: the kernel syscall context, `pctl` with every flag. Proof:
   FOG_DIS_08 to FOG_DIS_11, in both word sizes, each fixture's lines as purgatorio's `emu`
   prints them.
4. `load` through each Prog's own namespace (FOG_DIS_12), on slice 3's per-Prog environments;
   `ref FD` finalization (FOG_DIS_13). Proof: both, in both word sizes.
5. `dial`, `announce`, `listen`. Proof: FOG_DIS_38, in both word sizes, each line as
   purgatorio's `emu` prints it.
6. Kill and notes as above. Proof: FOG_DIS_14 and FOG_DIS_37, in both word sizes.
7. The draw9 device in the namespace. Proof: Vaultfall, unchanged, exec'd in Fog, draws
   through `/dev/draw` and reads `/data`.
8. `file2chan`, then `/prog`. `export`, `stream`, `MREADONLY` and the prog device are brought
   ahead of this slice for Inferno's `sh` and the agent harness. Proof: FOG_DIS_36, in both word
   sizes, matching what purgatorio's `emu` prints for the same fixture, but for the file that
   Fog's kernel names at the front of an error where Inferno's names none; and purgatorio's
   agent, unchanged, passing its namespace self test and making the tool call purgatorio's
   llm9p bridge asks for in its mock mode, as its `test/run.sh` checks both under `emu`.
9. The general scene device: its own spec first, then meshes, textures, materials, nodes, lights
   and cameras as files, rendered by the WebGPU and Vulkan targets, with Vaultfall moved onto
   it. Proof: a Limbo program on one machine renders a lit, textured,
   moving mesh on another machine's GPU.

## Out of scope for v1

Signature checking of `SMAGIC` modules, JIT compilation (`MUSTCOMPILE` modules fail exec),
Inferno's `$Draw`, `Draw->Context`, `wmlib` and Tk, and every Sys function `sys.m` does not
declare.
