# Verification, Testing & Formal Quality Engineering

Fog maintains an exceptionally rigorous software verification process. Every component is subjected to a four-tier testing gauntlet designed to detect logic errors, race conditions, and edge-case failures.

---

## 1. The Quality Gauntlet

```
┌────────────────────────────────────────────────────────────────────────┐
│                        Tier 1: BDD Specifications                      │
│        Human-readable Gherkin feature scenarios (.feature files)       │
│                  Executable via Reqnroll and xUnit                     │
├────────────────────────────────────────────────────────────────────────┤
│                Tier 2: Concurrency Exploration (Coyote)                │
│    Systematic exploration of async interleavings and scheduler state   │
│             Zero race conditions, deadlocks, or task leaks             │
├────────────────────────────────────────────────────────────────────────┤
│                 Tier 3: Mutation Testing (Stryker .NET)                │
│          Synthesizes mutants (boundary inversions, statement drops)   │
│           Strict mutation score threshold: 90% - 100% kill rate        │
├────────────────────────────────────────────────────────────────────────┤
│                      Tier 4: Coverage & CRAP Score                     │
│               Line & branch coverage thresholds enforced               │
│          Change Risk Anti-Patterns (CRAP) score capped at <= 30        │
└────────────────────────────────────────────────────────────────────────┘
```

Methods already above the CRAP limit when it was first enforced are recorded, with the complexity
they were accepted at, in [`quality/crap-accepted.json`](../quality/crap-accepted.json). The gate
still fails if one of them grows more complex or if any other method exceeds the limit; splitting
an accepted method below the limit needs no change to the file.

---

## 2. Executable Specifications (BDD with Reqnroll)

Instead of opaque test cases, Fog's behavior is specified in Gherkin feature files across each test project:

* **Kernel Behavior:** [`NinePSharp.Fog.Kernel.Tests/Features/`](../NinePSharp.Fog.Kernel.Tests/Features/) covers `Processes.feature`, `Descriptors.feature`, `Pipes.feature`, `Files.feature`, and `Renumber.feature`.
* **Shell Behavior:** [`NinePSharp.Fog.Rc.Tests/Features/`](../NinePSharp.Fog.Rc.Tests/Features/) covers `RcSyntax.feature`, `RcExecution.feature`, and `RcInteractive.feature`.
* **Gefs Storage:** [`NinePSharp.Fog.Gefs.Tests/Features/`](../NinePSharp.Fog.Gefs.Tests/Features/) covers tree balancing, superblocks, arena compaction, and crash recovery.
* **Authentication:** [`NinePSharp.Fog.Auth.Tests/Features/`](../NinePSharp.Fog.Auth.Tests/Features/) covers `KeyFs.feature`, `AuthSrv.feature`, and `AuthFid.feature`.

Every scenario is checked in CI and can be executed with standard test runners:
```sh
dotnet test NinePSharp.Fog.Kernel.Tests/NinePSharp.Fog.Kernel.Tests.csproj
```

### Opt-in tests that need this machine

Scenarios that boot the 9front amd64 ISO in QEMU are tagged `@needs_9front`: the
`NinePSharp.Fog.Namespaces.Tests` interoperability scenarios and the `NinePSharp.Fog.Rc.Tests`
ones that drive a stock 9front terminal (rcpu, secstore). They need `qemu-system-x86_64` on the
path and an ISO at `FOG_9FRONT_ISO`, or at `~/9front/current.iso` when that is unset.

Other scenarios launch another program that a bare runner may not have. Each has a tag, an
environment variable that names the program, and is filtered out only while the program is
missing:

| Tag | Program | Names it |
| --- | --- | --- |
| `@needs_9front` | `qemu-system-x86_64` and the 9front ISO | `FOG_9FRONT_ISO` |
| `@needs_drawterm` | `drawterm` | `FOG_DRAWTERM` |
| `@needs_swtpm` | `swtpm` | `FOG_SWTPM` |
| `@needs_openssl` | `openssl` | `FOG_OPENSSL` |

`scripts/run-quality.sh` passes a `--filter` excluding each missing program's tag to every
`dotnet test`; when every program is present it passes no filter at all. Setting the environment
variable or putting the program on the path makes its tag run again. An explicit setting that
names a file that is not there is a failure, not a skip, as is a configured program that then
cannot start.

The Rc syntax, execution and interactive scenarios themselves do not need 9front: their expected
text was recorded from it. When an ISO is configured they also compare each scenario against
9front's own rc; without one that comparison is left out.

---

## 3. Concurrency Verification with Microsoft Coyote

Asynchronous and distributed systems are notoriously difficult to debug using conventional testing due to non-deterministic thread scheduling. Fog uses **Microsoft Coyote** in [`NinePSharp.Fog.Coyote.Tests`](../NinePSharp.Fog.Coyote.Tests/):

* **Controlled Scheduling:** Coyote takes control of the .NET task scheduler and timer providers.
* **Systematic Interleaving Exploration:** Iterates through thousands of possible thread interleavings to uncover:
  * Deadlocks between concurrent 9P requests
  * Race conditions during tree splits and merges in Gefs
  * Channel buffer corruption in `NinePSharp.Fog.Thread`
  * Desynchronization during transaction aborts

Run the Coyote suite via:
```sh
bash scripts/run-quality.sh --coyote
```

---

## 4. Mutation Testing (Stryker .NET)

Code coverage alone is insufficient: code can be executed without assertions truly validating correctness. Fog enforces **mutation testing** using Stryker .NET:

* **Mutation Rules:** Stryker injects defects into Fog source code (e.g., changing `<=` to `<`, dropping method calls, mutating string literals).
* **Thresholds:** A build fails if the test suite does not detect and kill **at least 90% to 100%** of injected mutants.
* **Configurations:** Each subsystem has a dedicated configuration:
  * `stryker-config-fog-kernel.json`
  * `stryker-config-fog-rc.json`
  * `stryker-config-fog-commands.json`, `-factotum`, `-auth` and `-net`, the four parts of Commands
  * `stryker-config-fog-gefs.json`
  * `stryker-config-fog-thread.json`
  * `stryker-config-fog-server.json`

To execute a targeted mutation run:
```sh
bash scripts/run-quality.sh --mutate fog-kernel
```

---

## 5. Automated Quality Script (`scripts/run-quality.sh`)

The repository provides a unified script for executing the entire quality verification pipeline:

```sh
# Run standard quality gate (build, test, code coverage, CRAP score analysis)
bash scripts/run-quality.sh

# Run full comprehensive gate (includes mutation testing, Coyote, and fuzzing)
bash scripts/run-quality.sh --full

# Run fuzz testing campaign
bash scripts/run-quality.sh --fuzz
```
