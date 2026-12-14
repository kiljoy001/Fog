# fog-process-grains-v1: Dis and WASM applications as Orleans process grains

Status: proposed. This document is a specification only; it changes no code.

Base: `origin/main` at `538603a` plus `dis-exec` at `53b2fb6` and `wasm-exec` at
`a2be860`. The WASM engine is frozen as of 2026-12-08: this feature wires the existing
`wasm-exec` runner, and adds no WASM engine, ABI, admission or component work. The
`orleans-cluster` branch is not part of this base and is not edited.

Sources read for this profile:

| What | Where |
| --- | --- |
| Process, `rfork`, `exec`, wait, notes | `NinePSharp.Fog.Kernel/Process.cs`, `Process.Notes.cs`, `FogKernel.cs`, `ExecLoader.cs` |
| Shared namespace grains | `NinePSharp.Fog.Namespaces/FogRootGrain.cs`, `IFogRootGrain.cs`, `FogRootState.cs`, `FogSharedRoot.cs`, `FogNamespaceAttachResolver.cs` |
| Namespace process and group grains | `NinePSharp.Namespaces.Orleans` 0.2.5 (`IVProcessGrain`, `IVProcessGroupGrain`) |
| Dis runner | `dis-exec`: `NinePSharp.Fog.Dis/DisLoader.cs`, `DisProgram.cs`, `DisSys.cs`, `DisDir.cs` |
| WASM runner | `wasm-exec`: `NinePSharp.Fog.Wasm/WasmLoader.cs`, `Preview1Host.cs`, `Preview1Module.cs`, `WasmHelper.cs`, `NinePSharp.Fog.Wasm.Helper/*` |
| Failure model | `docs/ARCHITECTURE.md` sections 2 to 4 |

---

## 1. Scope and non-goals

### 1.1 Goal

A Fog cluster runs each Plan 9 process as one Orleans grain keyed by its PID. A Dis
module or WASM application is exec'd by that grain, runs on the silo that exec pinned
it to, shares namespace, descriptor, environment and pipe state through dedicated group
grains, and reports its exit to its parent with the existing `Waitmsg` contract. A silo
death is visible to the parent as an error exit and never as a hang.

### 1.2 In scope

- A new PID process grain and the group grains it names.
- `rfork` as the placement boundary, with the exact state-sharing rules of Plan 9.
- `exec` as the pinning boundary, from successful loader commit until exit.
- The Dis path through the existing `ExecLoader` seam with Fog's `Process` as `$Sys`.
- The WASM path through `wasm-exec`'s existing loader and runner, including its helper
  and REAP behaviour.
- Wait, exit, kill and note-group semantics across silos.
- Silo-death error semantics.
- Machine-bound resource affinity.
- The test plan, fuzz surface and mutation configuration.

### 1.3 Out of scope

- New Dis slices beyond what `dis-exec` already provides; the display device, `dial`,
  `announce`, `listen`, `stream`, `export`, `file2chan` and the `/prog` filesystem.
- Any new WASM engine, ABI, admission, component or helper work.
- Migrating or checkpointing a running process. A process is not resumed on another
  silo.
- The `orleans-cluster` membership implementation. This feature uses the Orleans
  membership that `TestCluster` already runs, behind a small health adapter so the
  membership branch can merge later without changing process-grain contracts.
- Installing applications, mounting `/mnt/{app}`, or serving an application's file
  tree. Those build on this feature and are separate slices.

---

## 2. What exists today (measured)

### 2.1 Grains and group state

| Thing | Where | Exists | Holds today |
| --- | --- | --- | --- |
| PID process grain | `docs/ARCHITECTURE.md` sections 2 to 3 only | No | Nothing; this profile defines it |
| Shared root directory grain | `NinePSharp.Fog.Namespaces/FogRootGrain.cs`, `IFogRootGrain.cs`, `FogRootState.cs` | Yes, in the repo | Durable shared root entries (`/`, `/mnt`, `/bin`, `/n`), read-only to clients |
| Namespace process grain | `NinePSharp.Namespaces.Orleans` 0.2.5, `IVProcessGrain`/`VProcessGrain`, not in the repo | Yes, as a package | Durable process id, parent id, namespace group id, root channel and current directory |
| Namespace group grain | `NinePSharp.Namespaces.Orleans` 0.2.5, `IVProcessGroupGrain`/`VProcessGroupGrain`, not in the repo | Yes, as a package | Durable mount table only: `MountAsync`, `BindAsync`, `UnmountAsync`, `GetSnapshotAsync`, `CloneToAsync`, mounts-disabled and blocked-device flags |
| Descriptor group grain | `docs/ARCHITECTURE.md` only | No | Nothing. `DescriptorGroup` exists only as an in-memory package type |
| Environment group grain | `docs/ARCHITECTURE.md` only | No | Nothing. Each `Process` owns a local `RamFs` environment |
| Pipe grain | `docs/ARCHITECTURE.md` only | No | Nothing. `PipeDevice` and `PipeQueue` are in-process only |
| Note group grain | Not specified in the architecture table | No | Note groups are local `NoteId` values in one `FogKernel` |

Important distinction: the package's `IVProcessGrain` is a namespace data-plane grain,
not the PID process grain. It is keyed by a namespace process identity and stores
namespace channels. The PID process grain is new and must not be confused with it.

The in-memory kernel already has the model the grains need to carry: `VProcess` (id,
parent id, descriptor group, namespace group, root, current directory), `VProcessGroup`
(mount table), `DescriptorGroup`, and `VProcessTable` (`CreateInitial`, `Fork`,
`RforkNamespace`, `RforkDescriptorsAsync`, `Terminate`). These are local objects from
`NinePSharp.Namespaces`; they are not grains.

### 2.2 What `ExecLoader` and the runners need inside an activation

`ExecLoader` is the delegate

```csharp
ValueTask<ProgramMain?> ExecLoader(Process process, string path, ReadOnlyMemory<byte> header);
```

and `ProgramMain` is `Task ProgramMain(Process process, IReadOnlyList<string> argv)`.
Both runners therefore need one activation-local `Process`, not a remote proxy:

- A `Process` built from the grain's namespace, descriptor and environment groups, with
  `ReadImageAsync`, `Exits`, and the syscall surface both runners use.
- A local `FogKernel`-equivalent context that supplies `Loaders`, `Programs`, `Clock`,
  `Files`, `Pipes`, `Mounts`, `Srv`, `Cap`, `Ip`, `Host`, `Console`, `Nvram` and
  `Store`.
- The loader chain registered before `exec`; `DisLoader` and `WasmLoader` must be
  installed as ordinary `ExecLoader`s, not called specially by the grain.
- Loader reads to happen against the pre-exec process namespace, and a loader failure to
  leave the process unchanged.
- The runner's asynchronous calls to complete on the activation's silo. A parked Dis
  `Prog` (`DisVm.BlockCurrentOn`) and a WASM guest thread must not be serialized across
  Orleans calls.
- Dis: `DisVm` with `EndWithLastProg`, `DisSys.Create(process)` as the `Sys` native
  module, `DisProgram.RunAsync`, and `process.Exits(status)`.
- WASM: `WasmLoader` with `Preview1Module.Load(image, process, clock, limits)` or
  `WasmHelper.RunAsync(guest, image, argv, helperPath, limits)`; `process.Exits(status)`;
  `process.SetReaper`, `IsReaped` and `ReapAsync` for the helper; and `SyncAsync`,
  `RenumberAsync` and `PipeReadinessAsync` used by Preview 1.
- The kernel's terminal-status mapping: `ExitException` is the status, any other
  exception is `"sys: " + message`, and the parent sees `"{Text} {Pid}: {status}"` (or
  an empty message for success), exactly as `Process.RunAsync` does today.

The current `Process` constructor and `RunAsync` are internal and tied to a local
`FogKernel`. The feature must add a seam for a grain activation to build and run one
`Process`; it must not make the Dis or WASM runner aware of Orleans.

### 2.3 What is only in the documentation

The PID process grain, `DescriptorGroupGrain`, `EnvironmentGroupGrain`, `PipeGrain`, the
"pinned from exec until exit" invariant, and the silo-death-to-error-wait rule are
documented in `docs/ARCHITECTURE.md` but not implemented. The package's
`VProcessGroupGrain` is real but is narrower than the architecture table implies: it
holds only the mount table, not descriptors, environment or pipes.

---

## 3. Integration base: measurement and proposal

### 3.1 Merge measurements

Read-only `git merge-tree --write-tree` against `origin/main` (`538603a`):

| Merge | Result tree | Conflicts |
| --- | --- | --- |
| `origin/main` + `dis-exec` | `7faf2f8e62778ba7b648547975889f1128541dea` | None; exit 0 |
| `origin/main` + `wasm-exec` | `2ce9a54ba89650a98b8c76cd24bea04b251e0d47` | None; exit 0 |
| both, with merge base `origin/main` | `d921912e5f0a393b056f9dc8dc62ead0c9478279` | Five, listed below; exit 1 |

Each branch individually merges cleanly because each tip already contains
`origin/main`. The conflicts appear only when both are combined.

### 3.2 The five combined conflicts and their resolution

| File | Kind | Resolution |
| --- | --- | --- |
| `Fog.sln` | Both sides add different projects | Keep both: `NinePSharp.Fog.Dis`, `NinePSharp.Fog.Dis.Tests`, and all twelve Debug/Release project-configuration lines for each, in addition to the WASM helper project |
| `NinePSharp.Fog.Fuzzer/Program.cs` | Both add a fuzz target | Keep both `fog-dis` and `fog-wasm-9p`; the usage string lists both |
| `scripts/fuzz.sh` | Both add a target case | Keep both `fog-dis` and `fog-wasm-9p`; the usage string lists both |
| `docs/specifications/fog-v1-profiles/README.md` | Dis primary versus WASM primary wording | Keep `dis-exec`'s two rows: Dis as the primary workload and WASM as frozen |
| `NinePSharp.Fog.Wasm.Tests/Features/Preview1Errors.feature` | Semantic, not a union | Keep `dis-exec`'s `/dev` version. Both branches mount the store on `/` with `MountFlags.Create` (`a2be860`'s `32e9ecc` and `dis-exec`'s same change), so `/` is creatable and cannot be the ROFS example. `dis-exec`'s `a7bdb38` records exactly this failure and fixes it with `/dev` |

Auto-merged without conflict, and checked for duplication:

- `NinePSharp.Fog.Kernel/Process.cs`: both branches add the same reaper fields and
  methods and the same `SyncAsync`; the merge contains each once. `dis-exec`'s
  `MountStreamAsync` and `StreamDevice` are also present once.
- `NinePSharp.Fog.Kernel/FogKernel.cs`: the `Streams` device and the
  `MountFlags.After | MountFlags.Create` root mount are each present once.
- `NinePSharp.Fog.Kernel/NinePSharp.Fog.Kernel.csproj`: both `InternalsVisibleTo`
  additions and the `Storage` project reference merge correctly.
- `NinePSharp.Fog.Fuzzer/NinePSharp.Fog.Fuzzer.csproj`: both `Dis` and `Wasm` project
  references are present.
- `scripts/run-quality.sh`: both Dis and WASM coverage, mutation and fuzz cases merge.
- The new `NinePSharp.Fog.Storage` project is added identically by both branches and
  merges without conflict.

### 3.3 Proposed base

Create one integration branch from `origin/main` and merge `wasm-exec` first, then
`dis-exec` (the order does not change the result). Resolve the five files as in the
table, then build and run the existing gates before writing any process-grain code. Do
not build on only one branch: the feature needs both runners in one tree, and neither
branch alone contains both. Do not merge `orleans-cluster` into this base; its
membership work is independent and still in progress.

Expected cost: five small union edits, with the `Fog.sln` configuration block the only
mechanical one; one semantic test correction (`Preview1Errors.feature` keeping `/dev`);
no overlapping production logic. The merged tree must compile with the existing
`Fog.sln` and pass the existing unit and BDD suites before this profile's work starts.

---

## 4. Terms

- **PID**: the process identity. It is unique for the life of the cluster and is
  allocated from one cluster-wide id source.
- **PID process grain**: `NinePSharp.Fog.ProcessGrains.FogProcessGrain`
  (`IFogProcessGrain`), keyed by the PID string. It is the process.
- **Namespace group**: the durable mount table shared by processes that did not pass
  `RFNAMEG` or `RFCNAMEG`. It reuses `IVProcessGroupGrain`.
- **Descriptor group**: the durable descriptor slots shared by processes that did not
  pass `RFFDG` or `RFCFDG`.
- **Environment group**: the durable environment variables shared by processes that did
  not pass `RFENVG` or `RFCENVG`.
- **Pipe grain**: the durable queue of one pipe, named by both ends' descriptors.
- **Note group**: the set of processes that receive a posted note; a process's own PID
  is its default group.
- **Body fork**: `Process.Fork(flags, body)` with a CLR delegate. The body is not
  serializable.
- **Exec fork**: a child that is created and then execs an image path and argument list.
- **Host silo**: the silo an activation of a process grain is running on.
- **Terminal status**: the string a process exits with: empty for success, otherwise the
  `ExitException` message, a note, a trap, or an error.

---

## 5. Requirements

Each requirement is testable. "Existing behaviour" means the in-process
`NinePSharp.Fog.Kernel` tests remain the oracle unless the requirement says otherwise.

### 5.1 Process identity and lifecycle

**PG-001: One grain per live PID.**
Every live process must have exactly one `FogProcessGrain` activation keyed by its PID,
and no two live processes may share a PID. The PID allocator must be cluster-wide and
must not reuse a PID while any grain state for it is non-terminal.

*Test:* a property test allocates many PIDs concurrently across 3 silos and asserts
uniqueness and monotonic reservation; a cluster test asserts two `GetGrain` calls for
one PID resolve to the same activation identity.

**PG-002: Explicit state machine.**
A process grain's durable phase must be one of `Spawned`, `Running`, `Exited`, `Killed`
or `Failed`. Transitions are `Spawned -> Running` on a successful exec or body start,
`Running -> Exited | Killed | Failed`, and a failed exec leaves the phase unchanged. No
transition may leave a terminal phase.

*Test:* unit tests drive every transition; an FsCheck property asserts no transition
from a terminal phase ever succeeds and that the terminal status is immutable.

**PG-003: Spawn.**
`IFogProcessGrain.SpawnAsync(parentPid, flags, user, text, affinity)` must reserve
a PID, create the child grain with a parent link unless `RFNOWAIT`, create or share the
namespace, descriptor, environment and note groups according to `rfork`, and return the
PID before the child runs. A spawn whose placement cannot be satisfied must fail with a
syscall error, and the parent must not receive a child that never reports.

*Test:* a unit test checks the group ids and parent link for every flag combination; a
cluster test forces placement on another silo and reads the PID from the parent.

**PG-004: Exec is atomic.**
`IFogProcessGrain.ExecAsync(path, argv)` must read the image, run the registered loader
chain, and commit only after a loader returns a `ProgramMain`. A loader that returns
null for every format or throws `exec header invalid` must leave the image, descriptors,
environment, text and phase unchanged. The OCEXEC descriptors must be closed only at a
successful commit, as `Process.ExecAsync` does now.

*Test:* the existing Dis/WASM exec-refusal scenarios (bad magic, truncated header,
bad admission) run through the grain and assert the pre-exec descriptors and name are
still present.

**PG-005: Exec replaces the image once.**
A successful exec must set the process text, save argv, run the loaders' program, and
report its terminal status through the same rules as `Process.RunAsync`: an
`ExitException` gives its message, any other exception gives `"sys: " + message`, and a
normal return gives `"main"` before `Exits("main")` turns it into an empty status. A
second exec on a running process replaces the image atomically and keeps the pin.

*Test:* a managed program that returns, one that throws, and one that exits with a
status all produce the current Waitmsg text; a second exec is observed by the next
status.

**PG-006: Wait returns exactly one terminal message per child.**
The parent's `WaitAsync` must decrement its child count, return one `Waitmsg` per child
in terminal order, and fail with `no child` when it has none. A child that has already
exited must return immediately. A duplicate delivery from a retry or from the silo-death
watcher must be suppressed by `(childPid, execEpoch)`.

*Test:* `wait` twice for a child gives one message and then `no child`; two deliveries
of the same exit produce one message; an FsCheck property checks that the number of
messages equals the number of waited children.

**PG-007: Kill and notes.**
`IFogProcessGrain.KillAsync` must post the `kill` note, end the process and every
runnable unit in it (every Dis `Prog`, the WASM helper), and record `Killed` with status
`kill`. `PostNoteAsync(note)` must deliver one note to the process or to every member of
its note group except the sender; a note with no handler ends the process with the note
as its status, as `Process.Noted` does. `RFNOTEG` must create a new note group from the
cluster id source. A second kill must return the same terminal status and do nothing.

*Test:* kill a parked pipe reader and a spinning WASM helper; assert `text pid: kill`,
the descriptor's ORCLOSE file removed, and no helper left; post a note to a group of two
and assert both receive it while the sender does not; kill twice.

**PG-008: No rerun after terminal.**
The grain's state must be persisted at spawn, before exec commits, and at terminal. An
activation that finds a terminal status must return that status and must never run the
program again. An activation that finds `Running` on a different host silo than the one
recorded must treat the process as failed with an error status, not resume it.

*Test:* stop and restart a silo with a terminal child and assert the status is unchanged
and the program's side effect happens once; simulate a state with a different host and
assert `Failed` with a non-empty status and no run.

**PG-009: Authorization.**
Only the parent, a process of the same user, or the host owner may wait on, kill or post
a note to a process. An unauthorized call must fail with `permission denied` and must
not change the process. A spawned child may always report to its parent.

*Test:* a foreign user's kill and note are refused; the parent and host owner succeed.

### 5.2 Exec pinning and activation locality

**PG-010: The loader chain is the only exec path.**
The process grain must build the same loader list as the local kernel: managed
`\0fog` programs first, then every registered `ExecLoader` in order. The Dis and WASM
loaders must be registered by the silo configuration, not by the grain knowing their
types.

*Test:* a test loader that claims a prefix is registered and runs through the grain;
removing it makes the same image fail as an unknown format.

**PG-011: Exec pins the activation.**
A successful exec must set `Pinned = true` and record the activation's `SiloAddress` in
durable state. From that commit until a terminal status, the process must not be
migrated, must not call `DeactivateOnIdle`, and must not be reactivated on another silo
as the same running process.

*Test:* after exec, every read of `GetHostAsync` reports the same silo and the same
activation identity; the grain directory is not asked to move it.

**PG-012: A deactivation while running is a failure, not a pause.**
If the runtime deactivates a pinned grain anyway (memory pressure, graceful shutdown),
or if its silo dies, the process must be treated as terminated. Any later call must
return a terminal error status, and the parent must receive an error wait. It must not
silently resume on the next activation.

*Test:* `TestCluster.StopSiloAsync` on the child's silo makes the child's next call
return a terminal error and never rerun the side effect.

**PG-013: Only identifiers and terminal state are serialized.**
Grain state must contain no `Process`, `VProcess`, `DisVm`, `Instance<object>`,
`Task`, delegate, file handle or other live object. The activation-local `Process` and
its groups are rebuilt from ids and models. Every state type must have stable
`[GenerateSerializer]` ids.

*Test:* state round-trip tests and a codec test for every new state/model; a Roslyn or
reflection test asserts no forbidden type appears in a `[GenerateSerializer]` type.

**PG-014: Pre-exec spelling.**
The process grain must expose the pre-exec process for `ReadImageAsync` and namespace
lookups without committing a run. A loader's read must use the process's namespace and
must not change the process.

*Test:* a loader reads an image through a bind made in the process namespace; after a
refused image, the bind, descriptors and text are unchanged.

### 5.3 `rfork` placement and group grains

**PG-020: `rfork` is the placement boundary.**
A child created by `rfork` must receive a fresh PID and its own process grain. The child
may be placed on any eligible silo when its next action is serializable (an exec image
and argv). Placement must use Orleans placement, not a local `Task.Run`.

*Test:* a cluster test forces the child onto a different silo from the parent; the child
reports a different `SiloAddress`, and the parent's wait still works.

**PG-021: A body fork is local; an exec fork may be remote.**
`Process.Fork(flags, body)` carries a CLR delegate that cannot be serialized. It must
create the child grain on the parent's silo and install the body in that activation. A
fork followed by `exec` (the rc `execforkexec` path) must be free to place the child
remotely because only the image path and argv cross. `RFMEM` must also force the
parent's silo. A cross-silo body or `RFMEM` fork must fail with a syscall error rather
than pretend to share memory.

*Test:* an rc subshell stays on the parent's silo; an `exec` child is placed on another
silo; a forced remote `RFMEM` fork fails with a documented error.

**PG-022: Namespace sharing follows `rfork`.**
The namespace group id must be shared when neither `RFNAMEG` nor `RFCNAMEG` is given,
cloned with `IVProcessGroupGrain.CloneToAsync` for `RFNAMEG`, and emptied with
`InitializeEmptyAsync` for `RFCNAMEG`. A bind, mount or unmount by either process of a
shared group must be visible to the other, including across silos. `RFNOMNT` must
disable service mounts in that group.

*Test:* parent binds a grain-backed resource at `/n/shared`, a child on another silo
reads it; a child with `RFNAMEG` sees the old table and the parent does not see the
child's bind; `RFNOMNT` refuses a service mount.

**PG-023: Descriptor sharing follows `rfork`.**
The descriptor group id must be shared when neither `RFFDG` nor `RFCFDG` is given,
snapshotted for `RFFDG`, and emptied for `RFCFDG`. Shared descriptors must keep one
offset, one open instance and one OCEXEC flag across processes and silos. A close by one
owner must be visible to the other through the group grain. A descriptor whose provider
is machine-local may not be shared across silos; opening or sharing one must fail with a
documented error rather than alias a handle.

*Test:* write through one end of a shared descriptor and read through the other; a dup
or renumber changes both; a copied table does not see a later close; a machine-local
descriptor refuses a cross-silo share.

**PG-024: Environment sharing follows `rfork`.**
The environment group id must be shared when neither `RFENVG` nor `RFCENVG` is given,
copied for `RFENVG`, and emptied for `RFCENVG`. A write through `#e` by one process must
be visible to the other members of the shared group and not to a copied group.

*Test:* set a variable in the parent, read it in a child on another silo; a child with
`RFENVG` keeps the old value after the parent changes it; `RFCENVG` starts empty.

**PG-025: Pipe state is a grain.**
`pipe()` must create one `IPipeGrain` and two descriptor slots naming its read and write
ends. The grain must implement ordered bytes, the existing 256 KiB flow limit, hangup,
end-of-file after three empty reads, and non-destructive readiness queries. Both ends
must work across silos. A pipe grain's host silo dying must fail pending and future
reads and writes with an error, never hang.

*Test:* cross-silo read/write; readiness reports queued bytes and hangup; a killed pipe
silo makes the other end fail; the bounded queue blocks writers and releases on read.

**PG-026: Notes have groups.**
The default note group is the process's own PID. `RFNOTEG` must allocate a new group
from the cluster id source; `RFNOTEG` with a group id may join a same-user group.
`KillGroupAsync` must end every member. A process's note group must not be inferred from
its namespace, descriptor or environment group.

*Test:* a child with `RFNOTEG` survives a `kill` to the parent; killing the child's group
ends both; a foreign group join is refused.

**PG-027: The remaining flags keep their current meaning.**
`RFNOWAIT` must create a child with no parent link and no wait delivery. `RFREND` must
not silently share anything new; if rendezvous groups are still unimplemented, the flag
must be accepted as today and documented as no-op. Invalid combinations
(`RFFDG|RFCFDG`, `RFNAMEG|RFCNAMEG`, `RFENVG|RFCENVG`) must still fail `bad argument`.
`RFMEM|RFNOWAIT` must still be refused as today.

*Test:* the existing flag-validation unit tests run against the grain spawn path;
`RFNOWAIT` leaves the parent's child count unchanged; a no-wait child exits without a
delivery.

**PG-028: Group state reloads after activation.**
Every group grain must persist enough state to rebuild its in-memory group on another
activation: namespace mounts, descriptor slots and offsets, environment values, pipe
state and note membership. A process activation must join the existing group by id, not
create a fresh empty group.

*Test:* stop and restart a silo holding a group grain; the surviving process's group
still has the earlier mount/descriptor/variable/pipe/note member.

**PG-029: Placement is observed, not assumed.**
Tests must not infer placement from timing or from the client. The process grain must
expose its current `SiloAddress` and activation id through a test-visible call, and the
cluster tests must assert the addresses explicitly.

*Test:* a forced placement director puts the child on silo 2; `GetHostAsync` returns
silo 2 while the parent returns silo 1.

### 5.4 Dis path

**PG-030: Dis is an ordinary loader.**
The silo host must register `NinePSharp.Fog.Dis`'s `DisLoader.LoadAsync` as an `ExecLoader`. A
Dis image must be recognised by `XMAGIC`/`SMAGIC`, read at its detected word size, and
refused with `exec header invalid` if it cannot be parsed or has no `Command` `init` at
the entry PC. No Dis-specific branch may exist in the process grain.

*Test:* the `DisLoader` unit and property tests run unchanged; the grain exec of a bad
Dis image leaves the process unchanged.

**PG-031: `$Sys` is the activation's Process.**
`DisProgram.RunAsync` must receive the same activation-local `Process` that the grain
created. `DisSys.Create(process)` must bind every implemented function to that process's
`OpenAsync`, `CreateAsync`, `ReadAsync`, `WriteAsync`, `PReadAsync`, `PWriteAsync`,
`SeekAsync`, `DupAsync`, `Fd2PathAsync`, `IoUnitAsync`, `StatAsync`, `FStatAsync`,
`WStatAsync`, `FWStatAsync`, `DirReadAsync`, `RemoveAsync`, `ChdirAsync`, `BindAsync`,
`MountAsync`, `UnmountAsync`, `FauthAsync`, `PipeAsync`, `SleepAsync`, `Millisec` and
the print/fprint write paths. Those calls must reach the process's group grains, not a
second process.

*Test:* a Dis module reads a file mounted only in the process's namespace and writes to
its parent's pipe; the descriptor offsets and namespace are the parent's.

**PG-032: Dis exit status follows Inferno.**
An uncaught `fail:reason` must end the process with `reason`; any other uncaught
exception gives the exception text; returning from `init` and every spawned `Prog` gives
an empty status. The parent's `Waitmsg` must be `text pid: reason` for a failure and
empty for success.

*Test:* the `status.dis` fixture variants produce the existing statuses through the
grain.

**PG-033: A parked Prog does not block the grain.**
`DisVm.BlockCurrentOn` must park only the calling `Prog`; the process grain's grain calls
and other Progs must continue. The async native must resume on the same activation.

*Test:* a Dis program parked on an empty pipe while the parent writes; a concurrent
grain status call returns before the write.

**PG-034: Kill ends every Prog.**
Killing a Dis process must end every `Prog`, including a parked one, and close its
descriptors. The status is `kill`. This requires disvm-sharp's external-kill hook; if
the VM package does not provide it, this requirement is the blocking dependency for the
Dis kill test and must not be faked by abandoning the activation.

*Test:* kill a Dis process parked on a pipe and one spinning in a loop; both return
`kill`, and the ORCLOSE descriptor is removed.

**PG-035: Dis hello world through the grain.**
The integration test must install purgatorio's `echo.dis` (or the branch's equivalent
fixture) at `/bin/echo`, exec it as a grain child with a pipe as descriptor 1, assert the
pipe content, and assert the parent's wait message is empty.

*Test:* the `DisGrains` scenario named "A Dis hello world runs as a process grain".

### 5.5 WASM path

**PG-040: WASM is an ordinary loader.**
The silo host must register `wasm-exec`'s `WasmLoader` as an `ExecLoader` with its
clock, limits and optional helper path. Admission, preamble classification, component
refusal and the `exec header invalid` text must be exactly as they are in `wasm-exec`.
No WASM engine, ABI or admission code may be added or changed by this feature.

*Test:* the `WasmLoader` admission, preamble and component tests run unchanged through
the grain.

**PG-041: Both existing runners are usable.**
When no helper path is configured, the grain must use
`Preview1Module.Load(image, process, clock, limits).RunAsync`. When a helper path is
configured, it must use `WasmHelper.RunAsync(guest, image, argv, helperPath, limits)`.
The guest's WASI imports must act on the activation-local `Process`, including argv,
environment, descriptors, preopens, offsets and errors.

*Test:* the same `hello` and `report` fixtures produce the same output and status in
both modes; a preopen opened by the parent is visible to the child.

**PG-042: The helper is local to the host silo.**
A helper OS process belongs to the silo running the process grain. It must be started on
that silo, with the existing parent-death guard and the private loopback 9P channel. A
process grain with an affinity for a machine-bound resource must therefore be on that
resource's silo before a helper starts.

*Test:* the helper is a child of the process hosting the activation on that silo, the
private 9P channel is loopback only, and killing the process grain reaps it; the
existing `WasmReap` scenarios prove the parent-death guard.

**PG-043: REAP and kill are the same lifecycle.**
`kill` must set the reaper (`Process.SetReaper`), kill the helper tree, and produce
`kill`; a late helper exit must not overwrite it. A helper that is already gone must not
make the status hang. `IsReaped` must make the final status `kill` even if the helper
returns another code.

*Test:* the `WasmReap` scenarios run through the grain; a spinning guest is killed and
has no proc entry; the second kill returns the same status.

**PG-044: WASM exit status is unchanged.**
A normal return or `proc_exit(0)` gives an empty status; another code gives
`wasm-exit N`; a trap gives `wasm-trap: ...`; a kernel-ended process gives the kernel's
status. The parent's Waitmsg text keeps the existing `text pid: ...` form.

*Test:* the existing exit-status outline runs through the grain with the same examples.

### 5.6 Silo death

**PG-050: A parent's wait sees an error exit, never a hang.**
If the silo hosting a child dies while its parent waits, the parent's `WaitAsync` must
return one `Waitmsg` with a non-empty error status within a configured bound after
Orleans membership marks the silo dead (the test bound is 30 seconds). An empty success
status or an unbounded wait is a failure.

*Test:* three-silo cluster, child forced onto silo 2, child spinning, parent waiting;
`KillSiloAsync(silo2)`; the wait completes with a non-empty message. The test wraps the
wait in a 30-second `WaitAsync` so a hang fails the test.

**PG-051: A dead process is not restarted.**
After a silo death, a call to the child grain must return its terminal failure status and
must not execute the program again. The durable process registry must record the host
silo and an epoch, and the failure watcher must mark every running process recorded on
the dead silo as `Failed` exactly once.

*Test:* after the kill, call the child twice; both return the same error status and the
side-effect file is written once.

**PG-052: In-flight calls fail, never retry silently.**
A syscall or grain call in flight to the dead silo must fail with an error status, not be
retried on another silo in a way that could duplicate a write. The process's terminal
status must reflect the failure.

*Test:* a child blocked in a write to a grain-backed resource when its silo is killed;
the parent sees an error, and the resource records no duplicate write.

**PG-053: An orphan is reparented.**
A child on a surviving silo whose parent's silo dies must be reparented to the
supervisor (init) rather than left with a parent that can never wait. Its eventual exit
must be delivered to the supervisor, which discards it or reports it by the supervisor's
rule. This must not resurrect the parent.

*Test:* kill the parent's silo; the child continues, then exits; the supervisor observes
the exit; the child is not killed merely because the parent died.

**PG-054: Terminal status is durable and idempotent.**
The terminal status and the set of delivered wait messages must be durable before the
parent is notified. A retry of the notification, a reactivation, or a second kill must
not create a second wait message.

*Test:* deliver the same exit twice; one message; reactivate the parent and wait again;
`no child` after the one message.

**PG-055: Waits and kills on a dead grain are answered.**
`WaitAsync` and `KillAsync` on a process whose host silo is dead must return the recorded
terminal failure, not throw a transport exception to the program. A transport failure is
mapped to a syscall error only if no terminal record exists.

*Test:* kill the silo, then call kill and wait; both return the same non-empty record.

### 5.7 Machine-bound resources and affinity

**PG-060: Machine-bound resources have an affinity registry.**
Console (`#c`), TPM/KeyFs, a machine's physical listening port, and machine-local raw
devices must be registered with the silo that owns them, with a lease or epoch. The
registry must be readable from any silo and must not claim a dead silo is an owner.

*Test:* a fake resource registered on silo 1 resolves to silo 1; after killing silo 1 it
resolves to no owner.

*Implementation note:* `AffinityRegistryGrain` is durable (`affinity-registry`), keeps a
monotonic `Epoch` per registration, and marks records owned by a dead silo `Alive = false`
when `SiloFailureWatcher` reports the death; the watcher's bounded retry covers the
registry write. A resource re-registered after its owner died gets a new epoch. A process
records the epoch it saw at spawn; a later registration with a different epoch cannot
resume that process.

**PG-061: Affinity is placed before exec.**
A process that needs a machine-bound resource must be spawned or exec'd with its
affinity key; the placement must put the process grain on the owner silo, and activation
must verify that it is there. If the process is already active elsewhere, exec must fail
with a syscall error rather than run on the wrong machine.

*Test:* spawn with a fake console affinity on silo 1 and assert `GetHostAsync` is silo 1;
try to exec the same process on silo 2 and assert a documented error.

*Implementation note:* the caller puts the affinity key in `RequestContext` under
`fog-affinity-key`, which Orleans exposes to `FogProcessPlacementDirector` in
`PlacementTarget.RequestContextData`. The director resolves the owner from the affinity
registry and places there; it ignores a conflicting placement hint and throws
`OrleansException` with `sys: affinity not found`, `sys: affinity permission denied`, or
`sys: affinity unavailable` when the registry cannot supply a live owner. The activation
repeats the check before committing exec, covering a resource that moved after spawn.

**PG-062: Affinity is inherited only when the resource is shared.**
A child that shares the machine-bound resource (no new resource, shared descriptor or
namespace) inherits the parent's affinity and stays on the parent's silo. A child that
does not use the resource has no affinity and may be placed anywhere.

*Test:* a child that inherits an open console descriptor stays on the parent's silo; a
plain `exec` child is placed on another silo.

**PG-063: Losing the resource ends dependent processes.**
If the silo owning a machine-bound resource dies, every process that holds an affinity
for it must terminate with an error status and must not be retried on another silo. A
parent waiting sees the error wait.

*Test:* kill the affinity silo with a dependent child; the parent's wait is non-empty;
the child does not restart.

*Implementation note:* the membership sink first marks the dead silo's affinity records
and returns their keys, then fails processes recorded on that silo and processes holding
one of those keys even when they are on a surviving silo. The existing idempotent
pending-delivery path notifies the parent once.

**PG-064: An unknown or unavailable resource fails before exec.**
A spawn or exec naming an unregistered resource, or one whose owner is dead, must fail
with `not found`/`permission denied` (as appropriate) before the image runs. It must not
fall back to an arbitrary silo.

*Test:* unknown key and dead-owner key both fail; no output file is written.

*Implementation note:* placement rejects an unknown or dead key before the grain is
activated, so no image is written; the same messages are returned by the activation
guard for an exec after the resource moved.

### 5.8 Compatibility and observability

**PG-070: The in-process kernel path is unchanged.**
`FogKernel`, `Process.Fork`, `Process.WaitAsync`, the local `PipeDevice`, the local
`DescriptorGroup`, `RamFs` and every existing `NinePSharp.Fog.Kernel.Tests` scenario must
keep their current behaviour. The grain path is additive and selected by host
configuration.

*Test:* the existing kernel, rc, wasm and Dis suites pass without a TestCluster.

**PG-071: Grain state is versioned.**
Every new serializable state and model must carry stable `[GenerateSerializer]` `[Id]`
values, and a state version must be recorded so a later change can migrate.

*Test:* codec round-trip tests for every state; a version bump test rejects an unknown
version with a clear error rather than deserializing it as the current one.

**PG-072: Placement and lifecycle are observable.**
The process grain must expose, to tests and diagnostics, its PID, parent PID, phase,
terminal status, host silo, activation id, group ids and affinity key. These must be
read-only and must not change the process.

*Test:* a status call before and after exec/kill reports the expected phase and
addresses; the call is idempotent.

**PG-073: Tests use no real host and no external network.**
The cluster tests must use an in-process `TestCluster` with two or three silos and
loopback only. They must not start a real silo host, chain, drawterm or external
service. A WASM helper, if used, is a local OS process on a loopback socketpair.

*Test:* the test project's configuration has no external endpoints; the whole suite runs
with no network beyond `127.0.0.1`.

### 5.9 Secret and no-persist processes

**PG-074: A secret process keeps nothing secret in storage.**
Factotum is the motivating case: a process whose arguments or notes carry keys must
not be replicated across silos by durable state. A process becomes secret only at
spawn, by setting `FogProcessSpawnModel.Secret` to true in the spawn request. The state
records that fact, and exec, notes, rfork and every later call cannot set or clear it.

A secret process must never write its caller-supplied `Argv`, its waiting `Notes`, or
any secret argument value to:

- the process grain's durable state or its state codec;
- the descriptor, environment, pipe or note group grains;
- the process registry, including its `Text` and any pending delivery record;
- an exception message, a log line, the wait message, or any registry pending text.

Its durable state may carry only the identity and lifecycle facts needed to answer
waits and kills: PID, parent PID, phase, terminal status, the `Secret` flag, group ids,
host silo, exec epoch and the short program name used in the wait message. The registry
record for a secret process must carry no `Text`, `Argv` or `Notes`; the process grain
must redact those fields before every state write, including the exec commit, the
failure write and the terminal write.

A secret process is pinned to the silo on which it is spawned. If that silo dies, the
process is dead: it is not restarted, its argv and notes are not replayed, and a parent
waiting for it receives one non-empty error exit, never a hang and never a second
delivery. A secret process whose grain is deactivated or reactivated on its own silo,
without a silo death, is also terminal: it is Failed and never re-run, because its argv
was not persisted, and the parent gets one non-empty error. Pinning is the observable
contract; Orleans has no hard affinity primitive.

*Test:* a recording storage provider captures every grain-state read, write and clear
for the test cluster, and the test also captures log output. Spawn and exec a secret
process with a unique argv value and a unique note, run it on a silo, kill that silo,
and wait for the parent. Assert: the process is failed, pinned and not restarted; the
parent's wait has a non-empty error; no recorded write or log line contains the secret
argv, the note or the secret value; the registry record for that PID has no `Text`; the
side-effect file is written once. A second case deactivates and reactivates the grain
on its own silo and asserts the same Failed/no-re-run/one-error result.

---

## 6. Test plan

### 6.1 Projects and fixtures

- New production project: `NinePSharp.Fog.ProcessGrains`, referencing
  `NinePSharp.Fog.Kernel`, `NinePSharp.Fog.Namespaces` and `Microsoft.Orleans.Sdk`.
  `NinePSharp.Fog.Dis` and `NinePSharp.Fog.Wasm` are referenced by the test host only,
  so the process-grain project stays independent of either runtime.
- New test project: `NinePSharp.Fog.ProcessGrains.Tests`, referencing the production
  project, `NinePSharp.Fog.Dis`, `NinePSharp.Fog.Wasm`, `NinePSharp.Fog.Wasm.Tests`
  fixtures as needed, `Microsoft.Orleans.TestingHost`, `Reqnroll`, `FsCheck.Xunit` and
  the existing test-support conventions.
- Cluster fixture: mirror `NinePSharp.Fog.Namespaces.Tests/Support/FogNamespaceCluster.cs`
  with a three-silo `TestClusterBuilder(3)`, memory grain storage, and a configurable
  placement director that can force a child onto a chosen silo.
- Fixtures: purgatorio `echo.dis`/`cat.dis`/`status.dis` from `dis-exec`; the WASM
  `hello`/`report`/`spin-ready` fixtures from `wasm-exec`; a machine-bound fake resource
  grain registered on one silo.

### 6.2 Unit tests

- PID and note-group allocator: uniqueness, reservation, no reuse while non-terminal.
- State machine: every legal and illegal transition; terminal immutability.
- Flag mapping: `RFNAMEG`/`RFCNAMEG`, `RFFDG`/`RFCFDG`, `RFENVG`/`RFCENVG`,
  `RFNOTEG`, `RFNOWAIT`, `RFMEM`, `RFNOMNT`, `RFREND` and invalid combinations.
- Group grain operations: namespace mount/bind/clone/empty; descriptor install, dup,
  renumber, close-on-exec, shared offset; environment set/copy/clear; pipe read/write,
  flow limit, hangup, readiness; note membership and fan-out.
- Wait delivery: one per child, already-exited child, duplicate suppression, `no child`.
- Kill: spawned, running, parked, reaped helper, repeated kill.
- Exec refusal: bad magic, truncated header, failed admission, unchanged state.
- Affinity: known/unknown/dead owner; exec on wrong silo; inheritance.
- State codec round-trip for every new `[GenerateSerializer]` type.

### 6.3 FsCheck properties

Use `FsCheck.Xunit` `[Property(MaxTest = ...)]`, as `NinePSharp.Fog.Tests` and
`NinePSharp.Fog.Server.Tests` do.

- Allocating N PIDs concurrently across the allocator's grain yields N distinct ids.
- For every combination of namespace/descriptor/environment/note flags, the child's
  group ids match the Plan 9 sharing table (share, copy, empty) and no invalid pair is
  accepted.
- For any sequence of spawn/exec/exit/kill events, the phase never leaves a terminal
  state and the terminal status is stable.
- For any set of children, the number of wait messages delivered equals the number of
  children waited, and no child produces two messages.
- A duplicate `(pid, epoch)` notification never increments the delivered count.
- A child whose host is recorded on a dead silo is always `Failed`, never `Running`.
- A namespace snapshot clone followed by a read yields the same visible entries as the
  source.

### 6.4 BDD scenarios (Reqnroll)

`NinePSharp.Fog.ProcessGrains.Tests/Features/`:

- `ProcessGrains.feature`: spawn, exec, wait, exit status, kill, notes, no rerun, and
  illegal transitions.
- `RforkPlacement.feature`: a child on another silo; shared namespace through the group
  grain; copy/empty namespace; shared/copy/empty descriptors and environment; pipe
  across silos; note groups; body fork local and exec fork remote.
- `DisGrains.feature`: hello world, fail status, parked Prog, kill all Progs, exec
  refusal.
- `WasmGrains.feature`: hello world, argv/environment/preopens, exit status, helper REAP,
  exec refusal, frozen admission.
- `SiloDeath.feature`: parent wait error after `KillSiloAsync`, no restart, in-flight
  failure, orphan reparenting, repeated kill.
- `Affinity.feature`: placement on the owner silo, inheritance, dead owner, unknown
  resource, no fallback.

Every scenario has a stable requirement id in a tag, matching `PG-###`, as the existing
feature files do with `@FOG_*` and `@WASM_*`.

### 6.5 Cluster integration tests

Use `TestClusterBuilder(3)` in-process; no real hosts. Concrete cases:

1. **Dis hello world as a grain.** Install `echo.dis` at `/bin/echo`; parent spawns a
   child with a pipe as descriptor 1, execs it; assert the pipe holds the text and the
   parent's wait message is empty.
2. **rfork places a child on another silo.** Force placement with the test placement
   director; assert the child's `GetHostAsync` differs from the parent's; parent mounts a
   grain-backed resource in the shared namespace; the child on the other silo reads it
   through the same namespace group.
3. **Kill a silo mid-run.** Place a spinning child on silo 2; parent waits; call
   `TestCluster.KillSiloAsync(silo2)`; await the wait with a 30-second bound; assert a
   non-empty error status, exactly one message, no rerun on a later call.
4. **WASM hello and REAP.** Run the existing `hello` fixture through the grain; assert
   the pipe and empty status; run `spin-ready`, kill it, assert `kill` and no helper.
5. **Affinity.** Register a fake machine-bound resource on silo 1; spawn/exec a child
   that requires it; assert silo 1; kill silo 1; assert the parent's wait is an error and
   the child is not retried.
6. **Group reload.** Restart a silo; assert the surviving process still sees the shared
   namespace mount, descriptor, environment variable, pipe and note group.

Each integration test uses `WaitForLivenessToStabilizeAsync` after a silo kill and
asserts an explicit silo address, never a timing heuristic.

### 6.6 Fuzz

A parser exists in the Dis loader (`DisModule.Load`) and the WASM preamble/component
loader. The grain `exec` path must reuse those parsers unchanged, so the existing
`scripts/fuzz.sh fog-dis` and `scripts/fuzz.sh fog-wasm` targets remain the fuzz gate.
Add a scenario that feeds the same corpora through the grain's exec refusal path if the
target can host the loader without Orleans; otherwise the loader fuzz result is the
evidence and the grain test asserts the loader is the same delegate instance. Do not add
a fuzz target for a grain message that has no parser. The fuzz verdict is unchanged:
every input either loads a program or fails `exec header invalid`; no other exception.

### 6.7 Mutation and quality

- New `stryker-config-fog-process-grains.json` for `NinePSharp.Fog.ProcessGrains` with
  `test-projects` `NinePSharp.Fog.ProcessGrains.Tests`,
  `mutation-level: Standard`, and the repository's thresholds (`high`/`low`/`break` at
  100, or the current accepted threshold documented in the file). Use
  `disable-mix-mutants: true` if the project's static code warrants it, as the kernel
  config does.
- Stage 3's mutation scope is the lifecycle domain: `FogProcess.cs`,
  `FogProcessState.cs`, `FogProcessStateCodec.cs` and `PidAllocator.cs`. The Orleans
  activation wrappers (`FogProcessGrain.cs`, `PidAllocatorGrain.cs`) and the model and
  interface files are deliberately outside that scope because the Stage 3 unit suite
  does not activate a silo. Stage 5 adds the group grains and the TestCluster, and
  extends this config's `mutate` list to the wrappers and group grains once their
  cluster tests exist. The deferral must be recorded here, not left implicit in the
  config.
- Equivalent mutants in the codec are disabled at the line with a reason: the UTF-8
  BOM flag is not read by `GetBytes`, the writer and reader are disposed after the
  state is built, `MemoryStream.Flush` is a no-op, and the refused length/count paths
  all end in the same typed format exception.
- Add `fog-process-grains` to `scripts/run-quality.sh`'s `mutate` case and the
  full-gate loop, and add its coverage test to the `coverage_test` list.
- Add any new accepted CRAP debt with the exact complexity to
  `quality/crap-accepted.json`; do not raise the limit.
- The new project must pass the same coverage and CRAP gate as the rest of Fog.

### 6.8 Commands

```sh
dotnet build Fog.sln -m:8
dotnet test NinePSharp.Fog.ProcessGrains.Tests/NinePSharp.Fog.ProcessGrains.Tests.csproj
dotnet test NinePSharp.Fog.Kernel.Tests/NinePSharp.Fog.Kernel.Tests.csproj
dotnet test NinePSharp.Fog.Dis.Tests/NinePSharp.Fog.Dis.Tests.csproj
dotnet test NinePSharp.Fog.Wasm.Tests/NinePSharp.Fog.Wasm.Tests.csproj
FUZZ_SECONDS=30 bash scripts/fuzz.sh fog-dis
FUZZ_SECONDS=30 bash scripts/fuzz.sh fog-wasm
bash scripts/run-quality.sh
bash scripts/run-quality.sh --mutate fog-process-grains
```

`-m:8` keeps the build at the owner's eight-job limit. No command uses a real host, a
chain, or a network beyond `127.0.0.1`.

---

## 7. Order of work

1. **Base integration.** Create the integration branch, merge `wasm-exec` and
   `dis-exec`, resolve the five files as in section 3.2, build and run the existing
   kernel, Dis and WASM suites. Exit: clean build, no test regression.
2. **Kernel seams.** Add the activation-local process factory and the process-host
   abstraction (`Spawn`, `Fork`, `Wait`, `Kill`, group ids) without Orleans types in
   `NinePSharp.Fog.Kernel`; keep the local kernel path as the default. Exit: existing
   tests pass, and a local fake host can spawn and wait.
3. **PID grain and state.** Add `FogProcessGrain`, the PID allocator, durable phases,
   exec commit, terminal status, status call and codecs. Exit: unit tests for PG-001 to
   PG-014 pass.
4. **Group grains.** Add descriptor, environment, pipe and note grains; reuse
   `IVProcessGroupGrain` for the namespace. Exit: unit and property tests for PG-020 to
   PG-028 pass.
5. **Cluster lifecycle.** Wire the three-silo `TestCluster`, forced placement, spawn,
   exec, wait and kill. Exit: PG-029 and the first cluster scenarios pass.
6. **Dis integration.** Register `DisLoader` in the test host, run the hello/fail/parked
   and kill scenarios. Exit: PG-030 to PG-035 pass; note any disvm-sharp kill dependency.
7. **WASM integration.** Register `WasmLoader`, run the existing Preview 1 runner and
   helper/REAP scenarios. Exit: PG-040 to PG-044 pass with no engine changes.
8. **Silo death.** Add the registry, membership watcher, idempotent delivery and orphan
   rule. Exit: PG-050 to PG-055 pass with `KillSiloAsync`.
9. **Affinity.** Add the affinity registry and placement verification; test owner,
   inheritance, dead owner and no fallback. Exit: PG-060 to PG-064 pass.
10. **Quality gate.** Add the Stryker config, script cases and coverage entry; run the
    unit, BDD, property, fuzz and mutation gates. Exit: the new project passes the same
    gate as the rest of Fog, and the full merged solution builds with 8 jobs.

---

## 8. Dependencies, risks and open decisions

1. **disvm-sharp external kill.** PG-034 needs the VM package's host-facing termination
   hook (`Dis.md` item 5). If it is not available in the pinned version, the Dis kill
   scenario is blocked and must be recorded as such; it must not be simulated by
   abandoning the activation.
2. **Descriptor sharing across silos.** A shared descriptor group is straightforward for
   grain-backed providers. A descriptor whose provider is a machine-local device cannot
   be shared; PG-023 makes that an explicit error. The implementation must not alias a
   local handle across silos.
3. **Body forks.** `Process.Fork(flags, body)` carries a delegate. PG-021 keeps that
   local. Any future desire to place managed bodies remotely needs a serializable
   program representation, which is out of scope.
4. **`RFREND`.** The current kernel accepts it as a no-op. PG-027 preserves that until
   rendezvous groups are implemented; it must not be presented to applications as
   working sharing.
5. **Membership branch.** `orleans-cluster` is not in the base. PG-050's watcher uses a
   small `ISiloHealth` adapter over the framework's membership so the membership branch
   can be merged later without changing the process-grain contract. Do not edit or merge
   that worktree here.
6. **WASM freeze.** PG-040 to PG-044 are wiring and lifecycle only. A bug that requires
   changing the WASM engine is out of scope for this profile and must be recorded
   against the frozen engine rather than fixed here.
7. **Pinning is not a runtime guarantee.** Orleans has no hard affinity primitive;
   PG-011 and PG-012 define the contract as "stay active, and if the runtime deactivates
   you anyway, you are dead". The tests assert the observable contract, not an internal
   activation flag.
