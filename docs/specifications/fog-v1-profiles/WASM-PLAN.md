# WASM applications: implementation plan

Status: plan for review. No code is proposed here beyond what already exists on the
`wasm-exec` branch. The profile contracts are [Wasm.md](Wasm.md),
[WasiNamespace.feature](WasiNamespace.feature), [WasiPreview2.feature](WasiPreview2.feature),
[WasmComponents.feature](WasmComponents.feature) and [WasiDifferential.feature](WasiDifferential.feature).
This plan covers build-order step 4 only: the WASM exec formats and the WASI bridges.
Step 5 (services as Orleans grains at `/mnt/{app}`) is out of scope.

The objective is a WASM application at `/bin/{app}` execing as one Fog kernel process, with
Preview 1 core modules first and Preview 2 components second, each WASI call mapped onto the
process's own descriptors, namespace, environment and exit status as Wasm.md specifies.

## 1. What exists today

Preview 1 is substantially implemented and tested. Preview 2 has no implementation: there is
no component parser, no canonical ABI, no handle table and no Preview 2 host interface.

Baseline at `82bde0d`:

- `dotnet build NinePSharp.Fog.Wasm.Tests/NinePSharp.Fog.Wasm.Tests.csproj -c Release`
  succeeds with one pre-existing CA2000 warning in `Process.Notes.cs`.
- `dotnet test NinePSharp.Fog.Wasm.Tests/NinePSharp.Fog.Wasm.Tests.csproj -c Release --no-build`
  passes `167` of `167` tests.

### 1.1 Preview 1 code

| File | What it does |
| --- | --- |
| `NinePSharp.Fog.Wasm/WasmLoader.cs` | The kernel's exec loader. A file beginning `00 61 73 6d` is read to `ImageLimit` (64 MiB) and given to the Preview 1 module builder. It does not yet distinguish a core module from a component by the full eight-byte preamble. |
| `NinePSharp.Fog.Wasm/Preview1Module.cs` | Admission: no start section, exactly one 32-bit memory, no imported memory, memory exported as `memory`, exported `_start: () -> ()`; instantiates with dotnet-webassembly and binds only `wasi_snapshot_preview1` functions with their WITX types. Snapshots the process's `/env` at start. |
| `NinePSharp.Fog.Wasm/Preview1Host.cs` | The Preview 1 bridge: argv/environment, fd read/write/pread/pwrite/seek/tell/close/renumber, fdstat, filestat, rights, path open/create/remove/rename/stat/times, readdir, poll_oneoff, clocks, random, sockets refusal, proc_exit. Kernel calls run synchronously on the guest's thread. `CopyLimit` is one mebibyte per call. |
| `NinePSharp.Fog.Wasm/HeldDirectories.cs` | Preopens from the descriptors the parent left open, path cleaning, escape refusal, identity checks against the namespace, and the application's own rename/close/renumber bookkeeping. |
| `NinePSharp.Fog.Wasm/GuestMemory.cs` | Checked ranges against the current linear-memory base, with widened arithmetic and a 2 GiB limit per span. |
| `NinePSharp.Fog.Wasm/Guest.cs` | Runs the compiled guest on a dedicated thread; maps the end of `_start`, `proc_exit`, kernel exit and traps to the status strings Wasm.md names. |
| `NinePSharp.Fog.Wasm/Preview1.cs`, `Errno.cs`, `Rights.cs`, `WasmBinary.cs` | WITX function stubs, errno numbers, rights bits including the directory set, and LEB128 reading. |

`NinePSharp.Fog.Wasi/Program.cs` and `NinePSharp.Fog.Wasm/WasiRunner.cs` provide `fog-wasi`,
the host runner used by wasi-testsuite and differential work: it boots a Fog kernel, copies a
host directory in, runs the module as a child, and writes the copy back.

### 1.2 Preview 1 evidence

| File | Coverage |
| --- | --- |
| `NinePSharp.Fog.Wasm.Tests/Features/Preview1Process.feature` | Exec, argv, environment, descriptor inheritance, admission refusals, memory limits, traps and exit status. |
| `NinePSharp.Fog.Wasm.Tests/Features/Preview1Descriptors.feature` | Read/write/pread/pwrite/seek/tell/close/renumber and pipes. |
| `NinePSharp.Fog.Wasm.Tests/Features/Preview1Paths.feature` | Preopens, escapes, open flags, directory identity, rename, readdir, links refusal. |
| `NinePSharp.Fog.Wasm.Tests/Features/Preview1Status.feature` | fdstat, rights narrowing, filestat, times, append/advice/allocate. |
| `NinePSharp.Fog.Wasm.Tests/Features/Preview1Poll.feature` | `poll_oneoff` on descriptors and clocks. |
| `NinePSharp.Fog.Wasm.Tests/Features/Preview1Host.feature` | clocks, random, yield, sockets refusal. |
| `NinePSharp.Fog.Wasm.Tests/Features/WasiRunner.feature` | `fog-wasi` arguments, exit codes, host-directory copy and write-back. |
| `NinePSharp.Fog.Wasm.Tests/Steps/*.cs`, `Support/WasmDriver.cs` | Reqnroll bindings over a real `FogKernel` on `RamFs`, with a fixed clock. |
| `NinePSharp.Fog.Wasm.Tests/Fixtures/*.wat`, `trace/` | WAT fixtures and the Preview 1 trace interpreter, compiled and committed. |
| `NinePSharp.Fog.Wasm.Tests/WasmBinaryTests.cs` | LEB128 unit tests. |
| `NinePSharp.Fog.Wasm.Tests/Steps/AdmissionSteps.cs` | FsCheck property: any one byte changed in an admitted module is admitted or refused, never another failure. |
| `NinePSharp.Fog.Fuzzer/FogWasmFuzz.cs`, `corpus/fog-wasm/` | AFL/SharpFuzz admission campaign for Preview 1 images. |
| `stryker-config-fog-wasm.json` | Mutation scope for `NinePSharp.Fog.Wasm` through `NinePSharp.Fog.Wasm.Tests`. |
| `scripts/wasi-testsuite.sh`, `quality/wasi-testsuite/fog.py`, `quality/wasi-divergences.json` | wasi-testsuite Preview 1 run through `fog-wasi`, with the expected-failure ledger. |
| `quality/wasi-controls.json`, `scripts/install-wasi-controls.sh` | Pinned Wasmtime, wazero, wasi-testsuite, uv and fuzzing tools. |

The design feature files under `docs/specifications/fog-v1-profiles/` are tagged `@design`;
the executable bindings live in `NinePSharp.Fog.Wasm.Tests/Features/` under the same
`@WASI_NS_*` tags. Preview 1 tags without an executable binding today are
`@WASI_NS_008`, `@WASI_NS_012`, `@WASI_NS_014`, `@WASI_NS_027` and `@WASI_NS_028`;
`@WASI_NS_011` is bound only for a kernel call that ends the process, not for a blocked read.

### 1.3 Documentation drift

These references point at files that do not exist and should be corrected in the first
bookkeeping slice:

- `Wasm.md` line 4 and lines 364-372 refer to `tools/WasmCompatibility.Tests` and
  `scripts/check-wasm-compatibility.sh`; neither exists.
- `docs/runtime-dependencies.md` line 11 repeats the `check-wasm-compatibility.sh` command.
- `Wasm.md` line 3 still says the exec formats and both bridges are pending, although the
  Preview 1 bridge is implemented and tested. After review, the status should distinguish
  Preview 1 (implemented, closeout slices below) from Preview 2 (pending).

## 2. Gap against Wasm.md

### 2.1 Preview 1

The bridge covers nearly every row of the kernel-call table. The remaining gaps are:

| Gap | Where today | What Wasm.md requires |
| --- | --- | --- |
| Preamble classification | `WasmLoader.LoadAsync` tests only the four-byte magic | The eight-byte core/component preamble is recognised; any other version or layer after the magic fails with `exec header invalid`. |
| `fd_sync`, `fd_datasync` | `Preview1.cs` lists them in `Unprovided`, returning NOSYS | The provider's durability: a null wstat that commits on gefs; NOTSUP from a provider without a durability guarantee; no effect on a descriptor not open for writing. |
| `NOSPC`, `ROFS` error mapping | `Preview1Host.Map` has no case; `Errors` has no constant | `file system full` is NOSPC, `mounted directory forbids creation` is ROFS. |
| Metering | absent | `meter=fog-host-io-v1`: one `p_host_calls` unit per host call, including invalid calls; validated calls charge full buffer capacity against `p_io_bytes` before IO; exhaustion exits with `host-call-limit` or `io-limit`, even over a zero exit. |
| Concurrent guest bound | absent | Bound how many WASM processes may run at once. |
| Containment | absent | A WASM application is a process like any other: the kernel kills it. The engine checks the process's pending kill or note at loop back-edges and at calls, so even a loop without imports is stopped. No fuel counter and no supervisor. |
| Blocked-read isolation (`@WASI_NS_011`) | only the "kernel call ends the process" case is tested | A blocked `fd_read` holds only the guest's thread; other processes keep running. |
| Memory growth (`@WASI_NS_008`) | implementation looks correct but is untested | A host access after guest memory growth reads the current base and validates the new range; no pointer or span survives a kernel call. |
| Trap cleanup (`@WASI_NS_014`) | cleanup is the kernel's normal exit path but is untested for WASM | A trap does not roll back writes; descriptors close; ORCLOSE files are removed. |
| wasi-testsuite (`@WASI_NS_028`) | the script and ledger exist but are not part of the local gate record | The pinned suite runs, and every expected failure is listed with a reason. |
| Differential harness | only the Preview 1 trace fixture and pinned controls exist | A runner compares Fog with Wasmtime and wazero/jco on the same tree, normalises traces, shrinks differences and enforces the ledger. |

None of these gaps requires changing the shape of the Preview 1 design: they are completion
and evidence work.

### 2.2 Preview 2

There is no Preview 2 code. Wasm.md requires a component layer that dotnet-webassembly does
not provide:

- parse the component binary at component-model `6c48079`, validate the profile, and refuse
  every gated feature or unlisted interface/function version with `exec header invalid`;
- instantiate the component's core modules with dotnet-webassembly, link them as the
  component's core instances and aliases say, and keep each module's memory separate;
- lower and lift every import/export value by the canonical ABI, including strings, lists,
  records, variants, flags, enums, tuples, options, results, `realloc` and `post-return`;
- keep resource handle tables for descriptors, streams, pollables and error values, with
  ownership, borrowing, drop and bound rules;
- provide `wasi:io`, `wasi:clocks`, `wasi:random`, `wasi:filesystem`, `wasi:sockets` and
  `wasi:cli` over the same process, path, right and error layer as Preview 1;
- implement non-blocking streams with read-ahead and pollables, and make stream drop,
  descriptor close and process exit unable to write into disposed memory.

## 3. Order of slices

Each slice follows the repository's rule: Gherkin features first, then failing tests, then
code. Every production slice runs the local build and its test project, then the gate's
`fog-wasm` mutation scope, plus fuzz and Coyote where noted. Mutation, fuzz campaigns,
wasi-testsuite and Coyote run only on the gate (`ssh fog-gate`), one run at a time, started
by the supervisor. No slice is pushed.

The order keeps the Preview 1 bridge green while the shared layer is extracted, and puts the
containment decision before component admission because components contain core modules.

| Order | Slice | Depends on |
| --- | --- | --- |
| 1 | X1 Documentation and status bookkeeping | — |
| 2 | P1-01 Preamble dispatch | X1 |
| 3 | P1-02 Durability (`fd_sync`, `fd_datasync`) | P1-01 |
| 4 | P1-03 Complete error mapping | P1-02 |
| 5 | P1-04 Memory-growth evidence | P1-01 |
| 6 | P1-05 Trap cleanup evidence | P1-01 |
| 7 | P1-06 Blocked-read evidence | P1-01 |
| 8 | P1-07 Metering and concurrent-guest bound | P1-01 |
| 9 | P1-08 Kill containment | P1-07 |
| 10 | P1-09 Preview 1 conformance record | P1-02..P1-08 |
| 11 | C1 Component parser and profile validation | P1-09 |
| 12 | C2 Core-module linking | C1 |
| 13 | C3 Canonical ABI | C2 |
| 14 | C4 `run` and process exit | C3 |
| 15 | C5 Resources and handle tables | C4 |
| 16 | C6 Shared bridge and filesystem metadata | C5 |
| 17 | C7 File streams | C6 |
| 18 | C8 Pollables, clocks, random, stdio, terminal | C7 |
| 19 | C9 Sockets refusal and remaining errors | C8 |
| 20 | C10 Read-ahead interleavings (Coyote) | C7, C8 |
| 21 | C11 Component metering | C4, C7 |
| 22 | C12 Differential harness for both previews | C9 |
| 23 | X2 Final step-4 gate and status update | all |

P1-04, P1-05 and P1-06 are evidence slices: they may expose no production change. They are
listed separately because each has a distinct design scenario and each must be seen passing
before Preview 2 starts.

## 4. Preview 1 slices

### X1 Documentation and status bookkeeping

Features: none; this slice makes the existing specification honest before code changes.

Tests: none. Checks: `git grep` for the removed paths; the plan's file references resolve.

Code:

- Correct `Wasm.md` status, the absent `tools/WasmCompatibility.Tests` and
  `scripts/check-wasm-compatibility.sh` references, and the stale line in
  `docs/runtime-dependencies.md`.
- Link this plan from `Wasm.md` and `docs/specifications/fog-v1-profiles/README.md`.
- Record which `@design` tags now have executable bindings, in the same place.

Gate: review only. Commit one documentation change.

### P1-01 Preamble dispatch

Features: new `NinePSharp.Fog.Wasm.Tests/Features/WasmExec.feature`:

- a core module (`00 61 73 6d 01 00 00 00`) runs with Preview 1;
- a component (`00 61 73 6d 0d 00 01 00`) fails with `exec header invalid` until C4, then
  runs with Preview 2 (the second half is added to this feature in C4);
- `00 61 73 6d 0d 00 00 00`, `00 61 73 6d 0d 00 01 01`, `00 61 73 6d 02 00 00 00` and a
  truncated header fail with `exec header invalid`;
- a failed exec leaves the process's descriptors and name unchanged.

Tests first:

- unit/property test `WasmPreambleTests` over the eight-byte classifier: exact core and
  component matches, every other byte combination classified as invalid or not-WASM;
- Gherkin scenarios above through a real fork/exec, reusing `Preview1Steps`;
- extend the `@WASM_CM_001` rows in the design feature with the executable binding.

Code:

- add `WasmPreamble.cs` with `Classify(ReadOnlySpan<byte>)`;
- make `WasmLoader` read the header, classify, and route core modules to `Preview1Module`;
  return `BadExec` for a component until C4.

Gates: local build and `NinePSharp.Fog.Wasm.Tests`; gate `fog-wasm` mutation; `fog-wasm` fuzz
with component headers added to `corpus/fog-wasm/`.

### P1-02 Durability

Features: new `Preview1Sync.feature`:

- on a gefs-backed directory, write to a descriptor, call `fd_sync`, and after reopening the
  store the bytes are present;
- `fd_datasync` has the same effect;
- a provider without a durability guarantee returns NOTSUP;
- `fd_sync` on a descriptor open only for reading is a no-op success;
- a descriptor without `FD_SYNC`/`FD_DATASYNC` is NOTCAPABLE before any provider call.

Tests first: Gherkin scenarios plus a unit test that the right is required. Use a small gefs
device from `NinePSharp.Fog.Gefs.Tests/Support` or a dedicated in-test store; do not add a
second file-server abstraction just for the test.

Code:

- decide and implement the durability capability. The proposed choice is a provider operation
  on the resource plane (`ResourceSync`/null wstat) that commits where the provider can and
  refuses as "unsupported" where it cannot; add `Process.SyncAsync(fd)` and
  `Process.DataSyncAsync(fd)`;
- remove `fd_sync` and `fd_datasync` from `Preview1.Unprovided`, add them to
  `Preview1Host.Functions`, require their rights, and map refusal to NOTSUP;
- implement the same path once, so C7 can call it.

Open question for review: whether the durability guarantee is a provider capability or a
null-wstat convention. The plan assumes a capability so ramfs does not silently pretend.

Gates: local build/tests; gate `fog-wasm` mutation; gefs tests if the provider operation
changes; no new fuzz target.

### P1-03 Complete error mapping

Features: extend `Preview1Process.feature` `@WASI_NS_022`:

- a provider that reports "file system full" reaches the guest as NOSPC;
- a provider that reports "mounted directory forbids creation" reaches the guest as ROFS;
- an unknown provider error remains IO.

Tests first: a test file server or a gefs memory device that injects each error; then the
Gherkin scenario. Today neither condition can be produced through `RamFs`, so the test fixture
must be explicit.

Code:

- add the two missing `Errors` constants if the providers already use those strings, or map
  the provider's actual strings;
- extend `Preview1Host.Map`;
- keep the Preview 2 error table in the same place so C6 maps the same strings to
  `insufficient-space`, `read-only` and `io`.

Gates: local build/tests; gate `fog-wasm` mutation; fuzz unchanged.

### P1-04 Memory-growth evidence

Features: extend `Preview1Process.feature` `@WASI_NS_008`:

- an application grows its memory between two file calls and uses a buffer on the newly
  allocated page;
- the second call reads the current base and validates the range;
- no span from the first call is reused.

Tests first:

- a new `Fixtures/grow-between-calls.wat` and its compiled `.wasm`;
- a trace script that fills the old page, calls `memory.grow`, then reads/writes from the new
  page;
- an FsCheck property over `GuestMemory.Check`/`Range` for boundary and overflow values,
  including ranges ending exactly at the last byte.

Code: no expected production change. If the trace exposes a stale base, fix `GuestMemory` or
its callers in the same slice.

Gates: local build/tests; gate `fog-wasm` mutation; rebuild fixtures with
`scripts/build-wasm-fixtures.sh`.

### P1-05 Trap cleanup evidence

Features: extend `Preview1Process.feature` `@WASI_NS_014`:

- a child holds `/tmp/scratch` open ORCLOSE;
- it writes `partial` to `/data/out` and traps;
- the wait message starts `wasm-trap: `, `/data/out` holds `partial`, and `/tmp/scratch` is
  gone.

Tests first: a new WAT fixture that opens an ORCLOSE file, writes, then executes
`unreachable`; the existing `Preview1Steps` can drive it.

Code: no expected production change; ORCLOSE and descriptor close are the kernel's normal
exit path. Fix only if the scenario shows a WASM-specific leak.

Gates: local build/tests; gate `fog-wasm` mutation.

### P1-06 Blocked-read evidence

Features: extend `Preview1Process.feature` or `Preview1Poll.feature` `@WASI_NS_011`:

- an application blocks in `fd_read` on an empty pipe;
- the parent continues to run other work while it is blocked;
- writing `x` to the other end returns `x`.

Tests first: a WAT fixture or a trace script that reads an empty pipe; the parent signals that
it ran before writing. Keep the timeout bound from `WasmDriver.Bound`.

Code: no expected production change; `Preview1Host.Wait` already blocks only the guest
thread. Fix only if the scenario shows otherwise.

Gates: local build/tests; gate `fog-wasm` mutation; add the blocked-read case to the Coyote
scenario in C10.

### P1-07 Metering and concurrent-guest bound

Features: new `WasmMetering.feature` with new tags `@WASM_METER_001` and `@WASM_METER_002`
(documented in `Wasm.md` after review):

- with a host-call limit of 10, the 11th import call ends the process with
  `host-call-limit`;
- invalid calls count against the limit;
- with an IO limit of 100 bytes, a 64-byte write succeeds and a second 64-byte write ends the
  process with `io-limit` before the kernel call;
- `proc_exit(0)` cannot hide either status;
- counters do not reset across calls;
- with a bound of N concurrent WASM processes, the N+1th exec waits or fails as the chosen
  policy says, and a process that ends, exits or is killed releases its slot.

Tests first: a WAT fixture that loops on `random_get` or `fd_write`; a unit test for the meter;
a two-process test for the bound.

Code:

- add `WasmMeter` with `p_host_calls` and `p_io_bytes`, shared by both previews;
- pass a `WasmLimits` value to the loader (defaults for tests; the production source is the
  operator's runtime lock, wired in a later slice);
- charge one unit at the top of every host function, before validation, and charge buffer
  capacity after the range is validated but before the kernel call;
- map exhaustion to the Wasm.md statuses inside `Guest.RunAsync` so a zero exit cannot hide
  it;
- add a kernel-level admission semaphore or equivalent for concurrently running guests.

Gates: local build/tests; gate `fog-wasm` mutation; fuzz unchanged (meter counts are tested
by mutation); the production runtime-lock source is a separate review item.

### P1-08 Kill containment

Containment is the kernel's normal kill of the process. There is no fuel counter and no
per-machine supervisor: a WASM application is an ordinary Fog process, and killing it is
killing a process. The engine checks the process's pending kill or note at loop back-edges
and at every host call, so an import-free loop still reaches a check and ends. This replaces
the fuel and supervisor alternatives in earlier drafts of this plan.

Features: new `WasmContainment.feature`:

- an application looping forever without host calls is killed, with `kill` as its wait
  status, and is cleaned up as any process is: descriptors close and ORCLOSE files are
  removed;
- an application looping with host calls is killed at a call, with the same status;
- a guest blocked in a host call is interrupted by the note and ends;
- the rest of the kernel stays responsive while the guest loops;
- a guest that returns or exits normally is unaffected;
- a killed guest releases its place in the concurrent-guest bound and its meter.

Tests first: a WAT fixture with an infinite loop and no imports; a fixture with an infinite
loop that calls a host function; a fixture that writes a file and holds an ORCLOSE descriptor
before looping; a test that writes `kill` to `/proc/{pid}/note` and waits. Assert the Waitmsg,
the closed descriptors, the removed ORCLOSE file, and that another process ran meanwhile.

Code:

- route the process's pending-kill/note state into the engine's execution check: the check
  runs at every loop back-edge and at every import call, and throws the process's exit
  exception, so `Guest.RunAsync` reports the same status a killed process has;
- no fuel decrement and no instruction budget; the check reads only the process state;
- keep the check overhead proportional to branches and calls, not to every instruction;
- the same check is reused by every core module of a component in C2.

Gates: local build/tests; gate `fog-wasm` mutation; extend the `fog-wasm` fuzz corpus with
modules whose loops and calls exercise the check. The kill scenario runs on the gate as part
of the WASM test project, not as a separate campaign.

### P1-09 Preview 1 conformance record

Features: bind `@WASI_NS_028` to an executable scenario or a documented gate command.

Tests: run `scripts/wasi-testsuite.sh` on the gate against the pinned suite and ledger; record
the result in the commit, including every expected failure and its reason. A ledger entry that
passes, a failure the ledger does not name, or a scenario tag no feature holds fails the run.

Code: no production change expected; correct `fog.py` or the ledger only where the profile
says Fog's behaviour is intentional.

Gate: `scripts/run-quality.sh --conformance` on the gate. This is the Preview 1 exit
criterion.

## 5. Preview 2 slices

All Preview 2 slices add executable features to `NinePSharp.Fog.Wasm.Tests/Features/` using
the existing `@WASI_P2_*` and `@WASM_CM_*` tags. The design files remain the source; the
tests project gets the bindings. Each slice adds fixtures built by a pinned toolchain and
committed, as Preview 1 already does.

### C1 Component parser and profile validation

Features: `ComponentAdmission.feature`:

- every `@WASM_CM_002` refusal row (unlisted interface, `wasi:http`, `wasi:clocks/timezone`,
  0.3, 0.2.13, a function newer than the imported version, wrong function type, missing or
  wrongly typed `wasi:cli/run`, async/stream/future/map/error-context/value import/start/
  fixed-length list, core module with start/shared memory, core module importing
  `wasi_snapshot_preview1`);
- `@WASM_CM_001` component preamble handling;
- `@WASM_CM_003` imports at 0.2.0, 0.2.3 and 0.2.12 validate together (execution follows in
  C4).

Tests first:

- `ComponentBinaryTests` with a test-only `ComponentBuilder` for malformed shapes;
- table-driven tests for the allowed interface/version/function sets, including the
  `exit-with-code` delta at 0.2.12;
- a test that the allowed table matches a committed snapshot of the pinned WIT under
  `Fixtures/wit/`;
- FsCheck property: truncation and any one-byte change either parse/validate or fail with
  `exec header invalid`, never another exception.

Code:

- `ComponentBinary.cs` (sections, index spaces, aliases, canonical options, start refusal);
- `ComponentModel.cs` (component types, core module types, function types, resource types);
- `WasiWorld.cs` (the Wasm.md allowlist and per-version function tables);
- `ComponentValidator.cs` (profile, gated features, import/export checks);
- `WasmLoader` routes a valid component to the validator but still returns `BadExec` until
  C4.

Gates: local build/tests; gate `fog-wasm` mutation; add `fog-component` to
`NinePSharp.Fog.Fuzzer` and `scripts/fuzz.sh`, with component seed corpus; run on the gate.

### C2 Core-module linking

Features: `ComponentLinking.feature`:

- `@WASM_CM_002` core-module rows now reach the linker and are refused there for the same
  reasons;
- `@WASM_CM_011` two core modules, each its own memory, linked through a function of the
  first; a list is copied across and neither memory is reachable from the other;
- a component with no core instances and no run is refused.

Tests first: unit tests on index spaces and instantiation order; a two-module WAT fixture
wrapped in a component; a test that an imported memory or shared memory is refused before
instantiation.

Code:

- `CoreInstance.cs`: instantiate each core module with dotnet-webassembly, bind only the
  component's core imports, keep each `UnmanagedMemory` separate, and give each module the
  P1-08 kill check at its loop back-edges and calls;
- `CoreLinker.cs`: typed delegates for core-to-core function imports, generated per signature;
- memory export selection from canonical options.

Gates: local build/tests; gate `fog-wasm` mutation; parser fuzz continues.

### C3 Canonical ABI

Features: `ComponentCanonicalAbi.feature`, binding `@WASM_CM_004`, `@WASM_CM_005`,
`@WASM_CM_006`, `@WASM_CM_007` and the list-copy half of `@WASM_CM_011`:

- strings in UTF-8, UTF-16 and Latin-1+UTF-16; invalid sequences and surrogates trap before
  any kernel call;
- misaligned pointers and ranges past memory trap; widened arithmetic never wraps;
- strings longer than `MAX_STRING_BYTE_LENGTH` and lists longer than `MAX_LIST_BYTE_LENGTH`
  trap;
- `realloc` returning an out-of-range or misaligned pointer, or calling an import, traps;
- `post-return` runs after results are read and may not call an import;
- records, variants, flags, enums, tuples, options and results round-trip.

Tests first: table-driven unit tests per type and per trap; FsCheck generators for strings,
lists, pointers and lengths; fuzz target for the decoder; WAT fixture `realloc-misbehaves`
variants.

Code:

- `CanonicalAbi.cs`: flatten/lift/lower for the value types, with a typed adapter per function
  signature;
- `GuestMemoryView` for the canonical ABI (reuse `GuestMemory` rules);
- `ReallocGuard`/`PostReturnGuard`: re-entrancy refusal, result-pointer validation;
- encoding options from the component type.

Gates: local build/tests; gate `fog-wasm` mutation; `fog-canonical-abi` fuzz campaign.

### C4 `run` and process exit

Features: `Preview2Process.feature`, binding `@WASI_P2_001`, `@WASI_P2_002`,
`@WASI_P2_003` and the exit part of `@WASM_CM_001`/`@WASM_CM_003`:

- a component with `wasi:cli/run` execed from `/bin/{app}`; get-arguments is the argv exec
  was given; get-environment is the process's environment; initial-cwd is none;
- run returns ok -> empty Waitmsg; err -> `wasm-exit 1`;
- exit(ok)/exit(err)/exit-with-code(0)/exit-with-code(N);
- a trap -> `wasm-trap: ` status;
- exec of an invalid component leaves the image unchanged.

Tests first: committed component fixtures built from a pinned Rust `wasm32-wasip2` toolchain
plus a test-only component builder for exit variants; Gherkin through fork/exec and
`WaitAsync`.

Code:

- `ComponentModule.RunAsync` on the guest thread, mirroring `Preview1Module`;
- resolve the exported `wasi:cli/run` at the declared version, lower its (empty) arguments,
  call it, lift the result;
- host `wasi:cli/{environment,exit}` over the process;
- an exit source in `Guest` for Preview 2 results, reusing the trap mapping.

Gates: local build/tests; gate `fog-wasm` mutation; parser and ABI fuzz continue.

### C5 Resources and handle tables

Features: `ComponentResources.feature`, binding the descriptor and table rows of
`@WASM_CM_008`, and `@WASM_CM_009`, `@WASM_CM_010`:

- a dropped descriptor traps on use; a handle of the wrong type traps; an index that names
  nothing traps;
- a borrowed handle is valid only for the call;
- the handle table is bounded; the handle past the bound traps.

The rows of `@WASM_CM_008` in which a stream or pollable outlives its parent land in C7 and
C8, when those resources exist; C5 establishes the table and descriptor rules they build on.

Tests first: unit tests on the table, ownership and type checks; Gherkin with a component
that drops and reuses handles.

Code:

- `HandleTable.cs`: type-tagged indices, owned/borrowed state, parent/child links, bound;
- `Resource.cs`: descriptor, stream, pollable and error records;
- drop closes the process descriptor and detaches children as Wasm.md requires.

Gates: local build/tests; gate `fog-wasm` mutation; fuzz the handle operations as input
(a small fuzz target or property tests).

### C6 Shared bridge and filesystem metadata

Features: `Preview2Paths.feature`, binding `@WASI_P2_007` through `@WASI_P2_012`
(preopens, get-directories duplicates, open-at, path resolution, flags, create/exclusive/
truncate/directory), `@WASI_P2_019` (read-directory), `@WASI_P2_020` (stat),
`@WASI_P2_021` (is-same-object/metadata-hash), `@WASI_P2_023` (rename-at) and
`@WASI_P2_026` (filesystem error codes).

Tests first:

- the existing Preview 1 suite must stay at 167/167 after the extraction;
- P2 trace component scripts over the same `RamFs` kernel;
- a brute-force path test over escapes and `..` cases, shared by both previews.

Code:

- extract the path/rights/stat/error logic from `Preview1Host` and `HeldDirectories` into a
  shared `WasiBridge` with a preview-specific error mapping, keeping Preview 1 behaviour
  identical;
- add `wasi:filesystem/{types,preopens}` resources and functions over the bridge;
- metadata hash from qid version/path, length and mtime with a per-process secret.

Gates: local build/tests; gate `fog-wasm` mutation; reopen `fog-wasm` fuzz; add path/string
generators to the canonical ABI fuzz.

### C7 File streams

Features: `Preview2Streams.feature`, binding `@WASI_P2_013` through `@WASI_P2_017`,
`@WASI_P2_024`, `@WASI_P2_025` and the append/sync/advise rows of `@WASI_P2_022`:

- read/write streams at their own offsets; `read` returns ready bytes; `check-write`;
  `blocking-read`/`blocking-write-and-flush`; `flush`;
- a failed write is reported once and the stream is closed afterwards;
- append-via-stream appends to an append-only file;
- sync commits on gefs and is unsupported elsewhere;
- offset independence between streams and descriptor-position calls;
- dropping a descriptor while a stream taken from it is alive traps (the stream row of
  `@WASM_CM_008`).

Tests first: P2 trace component scripts; gefs full-device fixture for P2_017; unit tests for
stream state after error/drop.

Code:

- input/output stream resources over the shared bridge; per-stream offsets via pread/pwrite;
- read-ahead buffer and pollable readiness for descriptors without positions;
- write permit accounting, flush, append and error resources;
- reuse `Process.SyncAsync` from P1-02.

Gates: local build/tests; gate `fog-wasm` mutation; fuzz stream lengths and capacities.

### C8 Pollables, clocks, random, stdio, terminal

Features: `Preview2Poll.feature` and `Preview2Cli.feature`, binding `@WASI_P2_004`,
`@WASI_P2_005`, `@WASI_P2_006`, `@WASI_P2_014`, `@WASI_P2_015`, `@WASI_P2_018`,
`@WASI_P2_027`:

- stdout/stderr streams on descriptors 1 and 2; stdin on 0; read-ahead bytes belong to the
  descriptor, not the stream;
- terminal only for the console;
- read on an empty pipe returns at once; pollable becomes ready on data, EOF and error;
- blocking-read holds only the guest thread;
- poll over stream pollables and subscribe-duration; empty list traps;
- dropping a stream while a pollable from its subscribe is alive traps (the pollable row of
  `@WASM_CM_008`);
- clocks and random as in Preview 1.

Tests first: P2 trace component scripts with a pipe fixture; a console fixture; timing bound
as in `Preview1Poll`.

Code:

- `Pollable`/`poll` over the process's descriptor readiness, reusing
  `Process.PipeReadinessAsync` and the 10 ms loop or a shared readiness wait;
- `wasi:clocks/{monotonic-clock,wall-clock}` and `wasi:random/{random,insecure,insecure-seed}`;
- `wasi:cli/{stdin,stdout,stderr,terminal-*}` resources;
- background read-ahead tasks that are cancelled on stream/descriptor/process disposal.

Gates: local build/tests; gate `fog-wasm` mutation; Coyote in C10.

### C9 Sockets refusal and remaining errors

Features: `Preview2Sockets.feature`, binding `@WASI_P2_028` and the remaining
`@WASI_P2_022` rows:

- create-tcp-socket, create-udp-socket and resolve-addresses fail with `not-supported`;
- link-at, symlink-at, readlink-at, non-append append-via-stream, access-time set and
  unsupported sync return the specified errors;
- cross-directory rename-at is `cross-device`.

Tests first: component scripts for each call; unit tests that no kernel call is made.

Code: host stubs that return the resource/error value without a kernel call; admission still
accepts the interfaces because Wasm.md lists them.

Gates: local build/tests; gate `fog-wasm` mutation.

### C10 Read-ahead interleavings

Features: `NinePSharp.Fog.Coyote.Tests/Features/WasmInterleavings.feature`, binding
`@WASI_P2_030` and the blocked-read half of `@WASI_NS_011`:

- read-ahead completes after its stream is dropped: bytes go to the descriptor if it is still
  open, nowhere otherwise; nothing is written into disposed guest memory;
- read-ahead completes after the descriptor is closed/reused;
- read-ahead completes after the process exits;
- a blocked guest read does not block the kernel.

Tests first: the Coyote scenarios; skipped unless the assemblies were rewritten.

Code:

- add `NinePSharp.Fog.Wasm.dll` to the rewrite list in
  `NinePSharp.Fog.Coyote.Tests.csproj`;
- cancellation/disposal in the read-ahead path: a generation or lease on the stream and
  memory, checked before writing back;
- no production change if the existing await boundaries already hold; the Coyote run proves
  it.

Gate: `scripts/run-quality.sh --coyote` on the gate. This is the one Coyote scope for step 4.

### C11 Component metering

Features: bind `@WASM_CM_012`:

- a component with a host-call limit of 10 and an IO limit of 100 bytes; the second 64-byte
  write ends with `io-limit` before the kernel call; 11 calls end with `host-call-limit`.

Tests first: component fixture parameterised by limits; direct unit test of the charge points.

Code:

- one meter per component instance, charged once per lowered import call, including invalid
  calls;
- charge every string/list length and total copy capacity before the kernel call;
- reuse the `WasmMeter` and statuses from P1-07, and the process kill check from P1-08 at each
  lowered import and at each core module's loop back-edges.

Gate: local build/tests; gate `fog-wasm` mutation.

### C12 Differential harness for both previews

Features: bind `@WASI_DIFF_*` in `WasiDifferential.feature`; add `WasiDifferential` executable
scenarios for the parts that can run without the controls (normalisation, ledger rules).

Tests first:

- script unit tests (normalisation, shrink, ledger validation) that run locally;
- a gate run of the full comparison.

Code:

- `scripts/wasi-differential.sh`: run the pinned controls and `fog-wasi` on the same starting
  tree, preopened as `/data`; run the same script through the Preview 1 trace module and the
  Preview 2 trace component; normalise inode numbers, times, cookies, metadata hashes, random
  bytes and clocks; compare names, types, lengths and contents; shrink a differing script;
- reject a difference the ledger does not name, a ledger entry that no longer differs, a
  ledger entry naming a missing scenario, and a call where the controls disagree;
- a script whose trace changes between two runs of one host fails as nondeterministic;
- `jco` on its pinned Node for the Preview 2 control.

Gates: local script unit tests; full run on the gate only. This is the step-4 evidence gate.

### X2 Final step-4 gate and status update

- Update `Wasm.md` status to implemented for Preview 1 and Preview 2, naming the remaining
  known limitations (no sockets, no network device, step 5 out of scope).
- Record that containment is the kernel's process kill, with the engine's back-edge and call
  checks, and that an import-free infinite loop is killed and cleaned up.
- Update the design feature files to point at their executable bindings, or mark the bound
  tags.
- Run the full gate: `scripts/run-quality.sh --full` on the gate, one mutation scope at a
  time, then fuzz and Coyote; record every result verbatim.
- Commit with the repository's long descriptive subject style. No attribution lines, no push.

## 6. Tests and gates by kind

| Kind | Where | When |
| --- | --- | --- |
| Gherkin acceptance | `NinePSharp.Fog.Wasm.Tests/Features/`, Reqnroll steps over a real `FogKernel` | Every slice, features written first and failing. |
| Unit tests | `NinePSharp.Fog.Wasm.Tests/*Tests.cs`, e.g. `WasmBinaryTests` | Every slice with pure code (preamble, parser, ABI, table). |
| Property tests | FsCheck in the tests project, as `AdmissionSteps` already does | Preamble dispatch, memory ranges, canonical ABI, path cleaning, admission. |
| Fuzz | `NinePSharp.Fog.Fuzzer` + `scripts/fuzz.sh` + `corpus/` | `fog-wasm` extended for both formats; `fog-component` for the parser; `fog-canonical-abi` for lifting. |
| Mutation | `stryker-config-fog-wasm.json`, scope `fog-wasm` | Every production slice; the gate, one run at a time, started by the supervisor. |
| Coyote | `NinePSharp.Fog.Coyote.Tests` | C10 and the blocked-read case; requires the Wasm assembly in the rewrite list. |
| wasi-testsuite | `scripts/wasi-testsuite.sh` | P1-09 and the final gate. |
| Differential | `scripts/wasi-differential.sh` | C12 and the final gate. |

The existing `stryker-config-fog-wasm.json` mutates all of `NinePSharp.Fog.Wasm`'s `*.cs` at
100% thresholds. Keeping the new code in that project avoids a second mutation scope; if the
project becomes too slow, split by file into `stryker-config-fog-wasm-preview2.json` and add
the scope to `scripts/run-quality.sh` in the same commit that creates it.

## 7. Fixtures and toolchains

- Preview 1 WAT fixtures and the trace interpreter keep the existing pinned WABT 1.0.34 and
  Rust toolchain in `scripts/build-wasm-fixtures.sh`.
- Preview 2 needs a component builder. The proposed pins are a fixed `wasm-tools` release for
  assembling/validating components and Rust's `wasm32-wasip2` target with `wit-bindgen` for
  the behavioral fixtures; both are added to `scripts/install-wasi-controls.sh` and
  `quality/wasi-controls.json` with archive hashes.
- Small malformed components are built by a test-only `ComponentBuilder` in C#, so admission
  tests do not depend on a toolchain.
- Every compiled fixture is committed, as Preview 1's are, so tests need no toolchain.
- The pinned WIT snapshot under `Fixtures/wit/` is committed with its source URL and commit;
  a test checks the host allowlist against it.

## 8. Decisions

Accepted at plan review:

1. **Durability** (accepted as proposed): a provider capability for `fd_sync`/`fd_datasync`,
   not a null-wstat convention.
2. **Containment** (changed and accepted): the kernel's normal kill of the process. A WASM
   application is a process like any other; the engine checks the process's pending kill or
   note at loop back-edges and at every call, so an import-free loop is stopped. There is no
   fuel counter and no supervisor. The wait status is the note's, `kill` for a kill, and
   cleanup is the kernel's normal exit path.
3. **Runtime metering source** (accepted as proposed): `WasmLimits` comes from the loader;
   the operator's runtime lock is a later slice.
4. **Project layout** (accepted as proposed): keep the component layer in
   `NinePSharp.Fog.Wasm` with one mutation scope.
5. **Preview 1 closeout order** (accepted as proposed): P1-02 and P1-03 land before Preview 2
   starts.
6. **Differential scope** (accepted as proposed): the single differential harness (C12) lands
   after the Preview 2 interfaces.

## 9. Out of scope

- Build-order step 5: WASM application services as Orleans grains mounted at `/mnt/{app}`.
- WASI Preview 3, async component-model features, streams/futures in the component model, and
  any gated feature.
- A network device, and therefore working `wasi:sockets`; the profile requires the interfaces
  to exist and return `not-supported`.
- Sockets over Plan 9, GPU/NPU passthrough, fuel instrumentation, and the Linux supervisor
  of Isolation.md. Containment is the kernel's process kill only.
- Pushing any branch.
