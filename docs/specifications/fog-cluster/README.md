# Fog on Orleans: the three-host cluster test

Status: proposal for review. No code, no tests and no deployment in this change.

> **Superseded in part (2026-12-23).** Cluster membership no longer goes through 9mint, a
> Tendermint chain or a control host. One data node, chosen by hand, serves one gefs over the
> network holding all cluster data, and Orleans's membership table is a file in it, kept under
> an exclusive lock so a table version is a compare-and-swap. There is no election; moving the
> data node is manual. What is built is described in
> [NinePSharp.Fog.Membership](../../../NinePSharp.Fog.Membership/README.md). The DID admission,
> chain and control-host parts below are kept for the record and do not decide.

This document follows the specification that already decides the shape:
[the Fog architecture](../fog-architecture/README.md) ("agreed direction; where an
older specification disagrees, this one decides"), and the concrete version-one
contracts in [fog-v1-profiles](../fog-v1-profiles/README.md),
[Membership.md](../fog-v1-profiles/Membership.md),
[AanSession.md](../fog-v1-profiles/AanSession.md),
[Records.md](../fog-v1-profiles/Records.md) and the
[swarm transport contract](../swarm-9p-transport/README.md).

It does not propose a parallel design. In particular it does not propose a shared
kernel, a shared PID space in grains, a native Orleans silo socket, or an external
database. Those are excluded below with the specification that excludes them.

## What the specifications decide

- **No shared kernel.** Each machine runs its own Fog kernel, with its own process
  table, descriptors, notes and devices. Machines join through the namespace, as
  `rcpu`/`exportfs` join Plan 9 machines. `docs/ARCHITECTURE.md`'s shared PID space
  in grains is superseded by the architecture's "No shared kernel" section.
- **Only WASM application services are grains.** A grain is a logical identity
  hosted on one silo at a time; a walk, open or read of `/mnt/{app}` reaches the
  activation. Process identity, descriptors and pipes are not grain state.
- **Orleans 10.3.1 membership is a 9P service stored in a 9mint chain.**
  [MembershipDid.md](../fog-v1-profiles/MembershipDid.md) maps the eight
  `IMembershipTable` methods and `IGatewayListProvider` onto DID-anchored transactions
  in the ABCI app of a 9mint (Tendermint v0.34.24) chain, reached over 9P through
  did9pfs. The single control host and its ephemeral table in `Membership.md` are
  superseded. There is no native silo or gateway listener in strict mode; Orleans
  bytes are carried inside `/transport/orleans`, a non-seekable duplex file in the
  authorized 9P export.
- **No external database or cache.** The swarm contract says an external SQL,
  Redis, HTTP or other non-9P provider makes a strict deployment nonconforming.
  ADO.NET, Redis, Consul and ZooKeeper clustering are therefore out, not merely
  unchosen. The 9mint chain is the replicated store the architecture now specifies:
  consensus-ordered, replicated state reached over 9P, not a single-host database
  behind a 9P facade (the superseded `Storage.md` design).
- **Fault tolerance belongs to the chain, not the silos.** The chain is the
  existing six-validator `euro-9mint-1` cluster and tolerates one validator failure.
  The three Fog silos are not validators, and the test adds no Fog validator and no
  fourth-validator step. A Fog silo's death does not reduce the chain's quorum. The
  C# Tendermint port remains optional future work behind the same records/CAS and
  did9pfs contract.

`UseDevelopmentClustering` and `UseStaticClustering` still exist in the installed
Orleans 10.3.1 packages (`Orleans.Runtime` and `Orleans.Core`), and the
`Microsoft.Orleans.Clustering.AdoNet` package exists at 10.3.1. They are rejected
here for the reasons above: development clustering opens native silo sockets and
keeps a primary-owned table, and an ADO.NET provider is an external database.

## What exists today (verified in this worktree)

| Piece | State |
| --- | --- |
| Grains: `FogRootGrain`, `FogSharedRoot`, the attach resolver, `BoundedNamespaceExport`, `FogAuthorizationAuthority`, `OrleansResourceAncestry` | Implemented in `NinePSharp.Fog.Namespaces`. Hosted only by `Microsoft.Orleans.TestingHost`: `NinePSharp.Fog.Namespaces.Tests/Support/FogNamespaceCluster.cs` starts **two in-process silos**, with self-signed certificates and `AddMemoryGrainStorageAsDefault`. |
| Production silo host | Absent. No project, executable or deployment starts a silo. |
| Membership provider | Absent. No `IMembershipTable`, `IGatewayListProvider` or clustering configuration exists in code. The store it will use is the owner's 9mint/secstorechain stack outside this repository: 9mint v0.34.24 with an ABCI app holding secstore ciphertext and DID documents today; membership records are an app extension specified by `MembershipDid.md`, not implemented there yet. There is no keyfs: DIDs replace passwords. |
| `/transport/orleans` | Specification only. No implementation, no step bindings. |
| Records core and 9P control tree | Implemented: `NinePSharp.Fog` (`fog-tx-v1` core) and `NinePSharp.Fog.Server` (`FogTransactionFileTree`, `FogNinePDispatcher`, `FogNodeListener`, `FogTlsClient`). Unit tests and three executable `FogControlCore.feature` scenarios; the profile scenarios are not bound. |
| AAN bootstrap/switch | Absent. Only the direct enrolled-node TLS profile exists. `AanSession.md` says the user parts were written for `fog-auth-v1` and must be redesigned for dp9ik before user AAN; the node parts are unaffected. |
| Fog kernel | Implemented in `NinePSharp.Fog.Kernel`. It mounts a 9P server over a descriptor/stream (`Process.MountStreamAsync`, `MountConnection`, `MountDevice`) and has no reference to `NinePSharp.Fog.Namespaces` or Orleans. |
| Kernel/userland and 9front interop | Implemented and bound in their own test projects, including `mount`, `srv`, `rcpu` and a live 9front terminal when the ISO is supplied. |

Reference direction (verified in the `.csproj` files, not inferred):

- `NinePSharp.Fog.Namespaces` references `NinePSharp.Fog.Server`, the NinePSharp
  namespace packages and `Microsoft.Orleans.Sdk`. It does **not** reference the
  kernel.
- `NinePSharp.Fog.Kernel` references neither `NinePSharp.Fog.Namespaces` nor
  Orleans.
- `NinePSharp.Fog.Host` and `NinePSharp.Fog.Wasm` reference the kernel and not the
  namespace package.

So the grains and the vproc are separate stacks today. The bridge below is what
joins them, and it is the architecture's own rule: a machine joins by mounting a
namespace over 9P, not by sharing kernel state.

## Kernel to cluster: mount the export, do not merge the kernel

Option 1 of the owner's question is the specification's design; option 2 (process
table, descriptors and mount table in grains) is the superseded
`docs/ARCHITECTURE.md` model and is out.

The concrete bridge already has both halves:

- **Server side:** the silo serves `BoundedNamespaceExport` on a `FogNodeListener`
  (TLS 1.3, mutual authentication, node certificate) at the host's one 9P endpoint.
  The dispatcher clones the shared root into a process-group grain per attach and
  applies the node's authorization view.
- **Client side:** `FogTlsClient.ConnectAsync` returns an `SslStream`; the kernel
  calls `Process.MountStreamAsync(stream, "/n/cluster", MountFlags.Replace, "/")`
  and then uses ordinary `open`, `read`, `write`, `create`, `stat` calls. For a
  stock client the same stream is driven by `NinePSharp.Client`.

Cost, stated plainly:

- Every kernel file operation on the mounted tree is a 9P round trip to the silo;
  latency is the host-to-host RTT (about 1 ms to edward, about 48 ms to
  rentonsoftworks over Yggdrasil), not local memory.
- The kernel holds one TLS stream and one 9P session per mount, with the export's
  bounded fids, requests and session lifetime. A broken stream fails the kernel's
  calls with `mount rpc error`/`i/o on hungup channel`, exactly as a local 9front
  mount does; the kernel reconnects with a fresh mount.
- The silo keeps no kernel state. A kernel process on host B is B's process; only
  the files it reaches cross the boundary.

**Where a kernel can create a file.** The shared root is deliberately read-only to
9P clients: `FogRootGrain.CreateAsync`, `WriteAsync`, `RemoveAsync` and
`CreateAndOpenAsync` all answer `permission denied`, and
`FogSharedRootTests.TheRootGrainRefusesEveryMutationFromAClient` asserts it. The
operator lays the root out (`FogSharedRoot.CreateEntryAsync`,
`MountApplicationAsync`). Creation therefore happens inside a writable application
grain mounted at `/mnt/{app}`, which is also the architecture's model for an
application service. Acceptance test (e) uses a minimal writable application grain
for this reason, not to work around the root's policy.

## Which `@FOG_V1_*` scenarios are bound

None of the profile scenarios are bound. The three feature files live under
`docs/specifications/fog-v1-profiles/` and are not included in any test project
(verified: the only specification files copied into a test project are the
`examples/*.tab` fixtures in `NinePSharp.Fog.Tests.csproj`). The solution's test
run does not discover or parse them. "Bound" below means a real Reqnroll step
definition observing bytes, side effects, versions, authority and ownership; there
are none for these tags.

### Membership.feature

No membership adapter or control service exists, so no scenario is bound.

| Tag | Scenario | Bound | Underlying code |
| --- | --- | --- | --- |
| `@FOG_V1_MEM01` | Initialization is idempotent and boot-bound | No | None. |
| `@FOG_V1_MEM02` | Insert races atomically change a row and table version | No | None; the records core supplies a transaction primitive, not the membership CAS. |
| `@FOG_V1_MEM03` | Update checks every optimistic-concurrency precondition (outline) | No | None. |
| `@FOG_V1_MEM04` | ReadRow and ReadAll cannot combine different revisions | No | None. |
| `@FOG_V1_MEM05` | IAmAlive is a self-bound update without table version mutation | No | No chain operation by decision; Orleans silo-to-silo probes are off-chain and a survivor signs death (MembershipDid.md). |
| `@FOG_V1_MEM06` | Defunct cleanup preserves recent death evidence and live members | No | None. |
| `@FOG_V1_MEM07` | Table identities do not authorize unrelated mutations (outline) | No | None. |
| `@FOG_V1_MEM08` | Gateway discovery routes only to configured 9P endpoints | No | None. |
| `@FOG_V1_MEM09` | Control restart invalidates old table identities | No | None. |
| `@FOG_V1_MEM10` | Unsupported fields and versions fail instead of being ignored | No | None; the record parser rejects closed-schema defects, but no adapter conformance exists. |
| `@FOG_V1_MEM11` | The wire mapping preserves every public membership field | No | None. |

### AanSession.feature

No AAN endpoint exists. The direct enrolled-node TLS profile (`FogNodeListener`,
`FogTlsClient`, `FogNodePolicy`) is implemented, but it is a different profile and
cannot claim these scenarios.

| Tag | Scenario | Bound | Underlying code |
| --- | --- | --- | --- |
| `@FOG_V1_AAN01` | Both owner kinds bootstrap without activating grains (user/node outline) | No | No `aname=aan` bootstrap root. Node direct TLS attach exists; that is not AAN. |
| `@FOG_V1_AAN02` | Real factotum signs a validated session-specific intent | No | The auth server and a factotum client exist, but no `fogaan-v1` claim. |
| `@FOG_V1_AAN03` | A valid signature in the wrong context cannot claim a session (outline) | No | None. |
| `@FOG_V1_AAN04` | The switch reply is an exact parser handoff boundary | No | None. |
| `@FOG_V1_AAN05` | A lost switch reply cannot cause parser guessing | No | None. |
| `@FOG_V1_AAN06` | Competing verified claims have one takeover winner | No | None. |
| `@FOG_V1_AAN07` | Switch requires quiescent bootstrap ownership (outline) | No | None. |
| `@FOG_V1_AAN08` | A stream is not resumable before its first authorized inner attach | No | None. |
| `@FOG_V1_AAN09` | Certificate rotation requires a fresh logical session | No | None. |
| `@FOG_V1_AAN10` | Knowing a session ID does not make the node proof valid for a user | No | None. |
| `@FOG_V1_AAN11` | Direct profile authentication cannot silently switch protocols | No | The direct profile exists but nothing tests that it refuses an `aan` switch. |

### Records.feature

The `fog-tx-v1` core and the direct-TLS control tree are implemented, and unit
tests cover most of the behaviours, but the profile scenarios themselves are
unbound and the wire-level acceptance is not run. `FogControlCore.feature` has
three different, bound scenarios; `Fog.Server.Tests/Features/ControlWire.feature`
and `Flushing.feature` are bound but are not the `@FOG_V1_TX*` scenarios.

| Tag | Scenario | Bound | Underlying coverage |
| --- | --- | --- | --- |
| `@FOG_V1_TX01` | Fragmented input has one frozen commit boundary | No | `FogTransactionTests.FrozenCommitRunsOnceAcrossConcurrentCallsAndLostReplies`; `ControlWire.feature` covers a fragmented real-TLS upload. |
| `@FOG_V1_TX02` | Malformed staging cannot become a partial valid request (outline) | No | `FogTransactionTests.ValidationAndOversizedSnapshotFailBeforeAnyEffect`, `FogBoundaryTests`, record tests. |
| `@FOG_V1_TX03` | Lost commit replies are resolved under the known transaction identity | No | `FogTransactionTests`, `FogTransactionClient` retry tests. |
| `@FOG_V1_TX04` | Expiring retry evidence never recreates an operation | No | `FogTransactionTests.ExpiryAndReleaseNeverRecreateKnownIdentities`. |
| `@FOG_V1_TX05` | Snapshot files describe one revision | No | `FogTransactionTests.CompletedSnapshotsOwnTheirBytesAcrossFilesAndReads`. |
| `@FOG_V1_TX06` | Retention does not preserve revoked access | No | `RetainedResultsRequireCurrentOwnerAuthority`, `RevocationWhileWaitingDoesNotExposeACompletedOutcome`. |
| `@FOG_V1_TX07` | Capacity is reserved before a requested effect | No | `CountAndByteReservationsAreReclaimedWithoutASpareSlot`, `UploadOffsetsSingleWriterCapacityAndTerminalSessionLoss`. |
| `@FOG_V1_TX08` | Flushing a commit orders replies without promising rollback | No | `Fog.Server.Tests/Flushing.feature` (bound, but not tagged `@FOG_V1_TX08`). |

The durable transaction ledger, service-specific schemas and the membership/storage
services are still missing; `NinePSharp.Fog/README.md` and
`NinePSharp.Fog.Server/README.md` say so.

## The smallest path to profiles step 2

The profiles README's order is: step 1, records plus the real factotum AAN
bootstrap; step 2, bind membership to the installed Orleans 10.3.1 interfaces and
form **two real silos with no native Orleans sockets**, proving fresh versus
resumed session behaviour. Three hosts is the same step with one more silo.

The slices below are ordered so each has a runnable exit test. Sizes are relative,
not estimates in days.

| # | Slice | Exit test | Risk |
| --- | --- | --- | --- |
| 0 | Bind `@FOG_V1_TX01`-`TX08` to the existing core and the real-TLS control tree; fill the gaps the tags expose (notably durable/replayed outcome evidence and retention authorization). | The eight scenarios run against a real `FogNodeListener`, not a mock. | Low. Most behaviour exists; this is wiring and missing boundary cases. |
| 1 | Replace the control-host transaction service with the **9mint-backed membership** on the live chain: extend the secstorechain ABCI app with DID-anchored `member_join`/`member_status`/`member_dead` and the `FogClusterOwner`-gated `member_cleanup`/`member_delete_all`, add the `/membership` did9pfs subtree, then implement the eight `IMembershipTable` methods and `IGatewayListProvider` over it. Bind `@FOG_V1_MEM01`-`MEM11` to the new mapping. | Three test DIDs on the live six-validator chain; a CAS race has one winner; a stale `(epoch, revision)` is rejected; a survivor-signed `member_dead` is accepted; a revoked DID is evicted; no native Orleans socket is opened. | Medium-high. The app and did9pfs exist, but membership is new app state, the signer/role rules, address-to-DID index and global table version are new adapter logic, and writes go to the live chain. |
| 2 | Implement `/transport/orleans` inside the authorized export: a non-seekable, connection-local duplex file opened after attach; a custom Orleans `IConnectionFactory` (and client outbound factory) that dials the gateway URI through the 9P/TLS endpoint and turns the file into the Orleans transport stream. Disable native silo and gateway listeners. | Two silos exchange membership and grain calls with `/transport/orleans` only; an endpoint audit shows no native Orleans ports. | **Highest.** The swarm contract is specification-only. The adapter must respect one read/one write outstanding, flush barriers, idleness versus EOF, and cancellation as stream termination. |
| 3 | Implement the AAN **node** bootstrap/switch: `aname=aan` root, clone/claim/tunnel, `fogaan-v1` node proof, quiescent switch, fresh TLS bootstrap, resume with the same leaf digest and generation. Bind the node cases of `@FOG_V1_AAN01`-`AAN04`, `AAN07`, `AAN11`. User AAN waits for the dp9ik redesign `AanSession.md` requires. | A session survives a deliberate carrier break and resumes; a lost switch reply closes the carrier instead of guessing; rotation refuses resumption. | High. This is the other major security-sensitive slice. |
| 4 | Add `NinePSharp.Fog.Silo`: an executable host that wires the Orleans silo, the membership adapter, the 9P node listener, the namespace export and the chain client; configuration, DID key and certificate loading. | One silo starts from a self-contained publish and serves its 9P endpoint; no native Orleans socket is open. | Low once 1-3 exist; mostly composition and configuration. |
| 5 | Form two silos on loopback over real TCP/TLS, then two across pop-os and edward, then add rentonsoftworks. | The acceptance test below, first with two silos, then three. | Medium; resource limits on edward and the 48 ms link to rentonsoftworks need measured timeouts. |

Slices 1 and 2 can be developed against the direct enrolled-node TLS profile
before slice 3, which shortens the first end-to-end run. That run must be labelled
a **transport/membership prototype**, not profiles step 2, because it cannot prove
fresh versus resumed sessions. Only after slice 3 may the two-silo milestone be
called step 2.

## The silo host and its configuration

Proposed project: `NinePSharp.Fog.Silo` (`net10.0`, executable, not packaged),
referencing `NinePSharp.Fog.Namespaces`, `NinePSharp.Fog.Server`,
`NinePSharp.Fog.Auth`, `NinePSharp.Fog.Client` and the main `NinePSharp.Fog`
library. One process per machine, run as the user, under `~/fog-cluster`.

Configuration (environment or a file in `~/fog-cluster/state/`):

| Key | Meaning | Example |
| --- | --- | --- |
| `FOG_SERVICE_ID` / `FOG_CLUSTER_ID` | The `(service_id, cluster_id)` pair, 1..64 ASCII each. | `fog` / `fog-cluster` |
| `FOG_NODE` | Enrolled node name and the `Tattach.uname` for the node profile. | `pop-os` |
| `FOG_NODE_BOOT` | Enrolled node boot identity (deployment value, not the Orleans generation). | `pop-os-2026-12-10` |
| `FOG_ENDPOINT` | The node's one 9P endpoint: numeric Yggdrasil address and high port. | `[200:9caf:5f08:1800:dafd:3924:b47:4a7f]:11111` |
| `FOG_TLS_NAME` | SAN/DNS identity of the node certificate. | `pop-os.fog` |
| `FOG_DID` / `FOG_DID_KEY` | The silo's `did:9mint` identity and its encrypted hybrid keyfile. | `did:9mint:pop-os`, `~/fog-cluster/certs/did/pop-os.key` |
| `FOG_CHAIN_ID` / `FOG_CHAIN_9P` | The live chain's id and the did9pfs 9P endpoint the membership adapter reads/writes. | `euro-9mint-1`, `[200:9caf:...:4a7f]:5649` |
| `FOG_CLUSTER_OWNER_DID` | The DID whose document holds the `FogClusterOwner` service entry; it signs cleanup/delete-all. | `did:9mint:fog-owner` |
| `FOG_CERT_DIR` | Node certificate and private key, mode 0600. | `~/fog-cluster/certs` |
| `FOG_STATE_DIR` | Logs, boot id, local state. | `~/fog-cluster/state` |
| `FOG_LIMITS_*` | The `foglimits-v1` values (transactions, snapshots, membership rows, sessions/fids/requests). | per Records.md |

There are **no silo and gateway ports** in the usual Orleans sense.
`MembershipDid.md` keeps `Membership.md`'s rule: an Orleans silo address is the
`(IP, port, generation)` tuple of the enrolled node's 9P endpoint; `ProxyPort` is that
same endpoint's port; the gateway list returns the logical
`gwy.tcp://IP:port/Generation`; the custom connection factory resolves it to the same
TLS/AAN/9P endpoint. The numeric address and port are the ones published in the
silo DID's `FogSilo9P` service entry (`tcp://[<yggdrasil>]:11111`), so they are
stable across the three LANs. The generation is fresh on every silo start; a
collision fails the join rather than aliasing an old address. The membership table
itself is read and written through did9pfs, not through a control host.

Deployment is user-level: `dotnet publish -r linux-x64 --self-contained` on
pop-os (SDK 10), `rsync` the publish directory to `~/fog-cluster/silo` on each
host, and start it with a `systemd --user` unit or `nohup`. rentonsoftworks has
only the .NET 8 runtime, so self-contained is required there; pop-os and edward
also use the same self-contained build so the three run identical bits.

## TLS and certificates

The only network endpoint a silo opens is the 9P listener, and that listener is
TLS 1.3 with mutual authentication. There is no separate Orleans TLS configuration
because there is no separate Orleans socket.

- **Material:** an operator-held CA and one leaf per host. Each leaf has
  `digitalSignature` key usage, an SAN for its `FOG_TLS_NAME`
  (`pop-os.fog`, `edward.fog`, `renton.fog`), and a validity window that covers the
  test. `FogTlsClient.ValidateServerCertificate` requires the SAN hostname, the
  validity window and the exact SPKI pin; `FogNodePolicy` also checks the enrolled
  node name and boot.
- **Private keys:** generated on the operator's machine or on the host, never
  committed. On each host the leaf key is `~/fog-cluster/certs/node.key`, mode
  `0600`, owner `scott`. The CA private key never leaves the operator's machine and
  is not copied to any host. Only the CA certificate (public) and each host's leaf
  certificate (public) are distributed.
- **Distribution:** `openssl`-generated, `rsync`/`scp` over the existing
  BatchMode ssh, then `sha256sum` checked on the host. No certificate, key or pin
  is written into git; a provisioning script and a `certs/README` may be committed,
  the material may not.
- **Enrollment:** every host's `FogNodePolicy` holds the three
  `FogNodeEnrollment(node, boot, spki, tls_name, enabled)` rows, so a leaf can be
  verified locally without a control call. A new boot or a rotated leaf is a policy
  replacement with a higher epoch, which fences old principals.
- **Rotation:** `AanSession.md` requires a fresh logical session after a leaf
  change. The direct profile reconnects with the new pin; the AAN profile must
  refuse resumption of the old session (`@FOG_V1_AAN09`).

## Grain storage

The architecture's target is files: grain state is a file on the 9P file server of
the machine that holds the data, read and replaced with a conditional write by qid
version, so a stale activation cannot overwrite a newer one. Not SQLite, not
Postgres, not a database behind a file interface. The 9mint chain is the replicated
control store (secstore, DIDs and membership); it is **not** grain storage and must not
become one.

For profiles step 2, the grains can use `AddMemoryGrainStorageAsDefault` (as the
current test cluster does) to prove membership, transport, placement and
reactivation. The limit must be stated in the evidence: with memory storage,
killing the silo that holds a grain's activation loses that grain's state. The
reactivated grain re-runs `FogRootGrain.InitializeAsync` and recreates its default
tree; the entry created in acceptance (b) does not survive (c).

To make (b) and (c) prove data continuity as well, add a small 9P-backed
`IGrainStorage` slice before claiming it: state under a per-service path on the
host that holds the data, with the qid-version conditional write the architecture
describes. This is architecture order step 1/5, not a database. Until then the
acceptance report says exactly which property was shown.

## How a client attaches through the cluster

- **Enrolled node (direct profile, available today):** TLS 1.3 with the node leaf
  to the node's 9P endpoint; `Tversion`; `Tattach` with `uname` = node and
  `aname` = `/`; `FogNamespaceAttachResolver` resolves the principal from the
  certificate, clones the shared root's process group, and returns the node's
  authorization view. The kernel uses this path.
- **Node (AAN profile, to be built):** the same TLS connection, then
  `Tattach aname=aan`, clone/claim/tunnel, write `switch\n`, and the logical 9P
  session runs inside stock AAN records. The logical export for a node is
  `runtime` (`/control`, `/transport/orleans`); for a user it is `fog` (`/mnt`,
  `/bin`, `/n`).
- **User (stock Plan 9 or Fog client):** dp9ik on the afid against the cluster's
  auth server, then `Tattach`; the attach resolver uses the user the afid layer
  authenticated. A stock 9front `srv`/`mount` or `import` works as it does against
  a 9front file server.
- **Orleans client:** gets the logical gateway list from `IGatewayListProvider` over
  the chain's `/membership` (Active DIDs, each with its `FogSilo9P` address and
  generation), then the custom connection factory opens `/transport/orleans` through
  that DID's 9P/AAN endpoint. No socket other than the 9P endpoint is opened.

## Acceptance test

Three silos: pop-os (16 cores, 94 GB), edward (2 cores, 7.8 GB), rentonsoftworks
(12 cores, 144 GB, about 48 ms away). The chain is the existing live
`euro-9mint-1` with six validators; the Fog silos are **not** validators, so stopping
edward's silo does not change the chain's quorum and no fourth validator is added.
The silo killed in (c) is edward; the 9P/Orleans path survives. Evidence records the
live chain id, height and app hash, and the dedicated test `cluster_id`.

### (a) All three silos join

- Read `/membership` through did9pfs (and, separately, through the Orleans adapter)
  and record the live chain id, genesis hash, height, app hash, `member_version`,
  `member_etag`, and every row's `did`, `address`, `generation`, `status`,
  `proxy_port`, `status_ticks` and `evidence`.
- Assert three `Active` rows for the dedicated test `cluster_id` and test DIDs (for
  example `did:9mint:fog-pop-os`), whose `address` is the DID's `FogSilo9P`
  `tcp://[<yggdrasil>]:11111` endpoint, one `(service_id, cluster_id)`, and no extra
  row; assert each join is signed by its own DID and the address matches the DID
  document.
- Assert every silo's endpoint audit (`ss -ltn` and `/proc/<pid>/fd`) shows only the
  9P listener and its local did9pfs/chain ports; no native Orleans silo or gateway
  port is open.
- Evidence: the rows and chain snapshot read from each host, and the endpoint audit.

### (b) An entry made through one host's gateway is visible through the other two

- Through silo A's Orleans endpoint (`/transport/orleans`), call
  `FogSharedRoot.CreateAsync(grains, "acceptance")` and
  `CreateEntryAsync("/probe-<id>", directory: false)`.
- Through silo B's endpoint and silo C's endpoint, read the same shared root and
  resolve `/probe-<id>`; assert the same `ResourceIdentity` (provider, process
  group, path), name and kind.
- Also attach a 9P client to B and C and walk `/probe-<id>`, so the visibility is
  shown on the 9P export, not only through the Orleans client.
- If the 9P storage slice is not yet in: repeat the read immediately (all three
  silos live). Do not claim state survival across (c) yet.

### (c) Killing one silo: the other two carry on, and the grain reactivates

- Stop edward's silo with `SIGTERM` (or `systemctl --user stop`); wait for the
  membership row to become `Dead` within the configured probe/membership timeout.
- Assert the chain is unaffected: the live chain's six validators keep committing,
  so the height advances across the kill. Record the height before and after. There
  is no Fog validator to lose and no fourth-validator step.
- Assert the Dead row was signed by a **surviving Active silo**, not by edward: a
  crashed silo cannot sign its own death, because only a DID's own key can update its
  document. The evidence names the detector DID and the block time.
- Assert pop-os and rentonsoftworks remain `Active`, the membership and gateway
  lists are readable through both, and a grain call through each succeeds.
- Call the grain whose activation was on edward through a surviving gateway; assert
  it activates on a surviving silo (Orleans activation log and a successful call),
  and record where.
- With memory storage, assert only reactivation and continued service; record that
  the created entry is gone and the default tree is re-initialized. With the 9P
  storage slice, assert the entry and its bytes survive and the conditional write
  rejects a stale activation.
- Restart edward and assert it rejoins with a fresh generation and a fresh
  `(epoch, revision)`; the row is accepted, and old-generation transactions are
  rejected.
- Separately, revoke edward's DID and assert its membership row is evicted and
  refused; the six chain validators are untouched, because a Fog silo has no
  validator role.

### (d) Resource numbers per host

For each host, before the test, at the peak of (b)+(c), and after:

- `VmRSS` from `/proc/<silo-pid>/status`; `ps -o pid,rss,%cpu,etime,comm` for the
  silo process.
- System CPU idle over a 30 s window from `/proc/stat` (or `mpstat 1 30` if
  installed), plus `cat /proc/loadavg`.
- Free memory and swap from `/proc/meminfo`; disk under `~/fog-cluster`.
- Baseline for scale: pop-os 94 GB total (about 48 GB available), edward 7.8 GB
  (about 5 GB available), rentonsoftworks 144 GB (about 129 GB available).

Report the table plus the edward constraint: 2 cores and about 5 GB available, so
the silo and any local did9pfs process must stay well under that. The chain's six
validators run elsewhere and are not part of the Fog process budget.

### (e) A kernel process on A creates; a kernel process on B reads

This is the test that proves Fog, not just Orleans. It is run over the direct
enrolled-node TLS profile first (available today) and repeated over AAN after
slice 3.

1. The operator mounts a minimal writable application grain at `/mnt/workspace`
   in the shared root (`FogSharedRoot.MountApplicationAsync`) and grants the
   enrolled nodes of pop-os and edward stat/walk/read/write on it. This is the
   application-service model, not a shared-root mutation.
2. On pop-os, a kernel process (`FogKernel`/`Process`) calls
   `FogTlsClient.ConnectAsync(pop-os endpoint, "pop-os.fog", pop-os pin,
   pop-os leaf)`, then `MountStreamAsync(tls, "/n/cluster",
   MountFlags.Replace, "/")`, then creates
   `/n/cluster/mnt/workspace/report` and writes a known payload.
3. On edward, a separate kernel process does the same against **edward's** 9P
   endpoint (`FogTlsClient.ConnectAsync(edward endpoint, "edward.fog", edward pin,
   edward leaf)`), mounts the cluster namespace, reads
   `/n/cluster/mnt/workspace/report`, and asserts the exact bytes and the file's
   kind/name.
4. Assert the application grain recorded one create and one write, and that B's
   read is associated with B's attach session (the export's session log), so the
   read genuinely went through B's silo and not through A's connection.
5. Repeat step 3 with B attaching over AAN (`aname=aan`, claim, switch) and assert
   the same bytes; this is the spec's final form of (e).

The test must fail if the kernel reads a local file instead of the mount: the
payload is generated per run, the grain is the only holder, and the read is
asserted against the grain's write count. A second variant mounts host A's own
namespace with `exportfs` and has B read it, which is architecture step 2's
machine-to-machine join; it is not a substitute for the cluster-namespace test
above.

## Port probe results

Method: a tiny listener bound to `0.0.0.0` and `::` on each host, wrapped in
`timeout 90`, then a connect from each pair; the listener logs the peer and answers
`ok`. The Yggdrasil addresses were used for silo-to-silo paths; the local LAN was
also checked for pop-os to edward. All listeners exited on their own; no probe
process remains.

| Port | pop-os | edward | rentonsoftworks | All directed pairs |
| --- | --- | --- | --- | --- |
| 564 | bind fails: `EACCES` (privileged, no sudo) | bind fails: `EACCES` | bind fails: `EACCES` | Not usable without privilege. |
| 11111 | open | open | open | Open in all six directions, plus pop-os LAN to edward. |
| 30000 | open | open | open | Open in all six directions. |
| 5433 | open | open | open | Open in all six directions. |
| 6379 | open | open | open | Open in all six directions. |
| 5649 (did9pfs) | open | open | open | Open in all six directions; one did9pfs on pop-os serves the live chain to all three silos. Unauthenticated, restricted to the Yggdrasil peers. |

The exact accepts were logged on each listener, including peer
`200:9caf:5f08:1800:dafd:3924:b47:4a7f` (pop-os), `201:4c9:e3c1:6c0f:f1d5:fda9:2c7b:9a60`
(edward) and `201:2bd3:1946:41ea:d21a:a129:2b2f:c3a6` (rentonsoftworks), and the
LAN peer `192.168.2.2` at edward. Round-trip times: edward about 1.1 ms,
rentonsoftworks about 47.8 ms.

Conclusion: use a high port, `11111` on all three, for the single 9P endpoint.
Port 564, the Plan 9 file-server port, cannot be bound without privilege and is not
required. Ports 30000, 5433 and 6379 need not be used by this design (no native
gateway, no database, no Redis); they are recorded only as connectivity evidence.
There is no test chain. Ports 26656-26658 are the **live `euro-9mint-1` chain** on
pop-os; Fog does not open or reconfigure them. The only new listener is did9pfs on
5649, which reads the live chain's RPC on loopback and serves the membership 9P tree.
Tests may write to the live chain; they use a test `cluster_id` and test DIDs, not the
chain's production records.

Existing services not to disturb, from `ss -ltn`:

- **edward:** 53, 80, 5432 (loopback), 5640, 6661, 6662, 8080, 10050, 10051.
- **rentonsoftworks:** 80, 2222, 4443, 5641, 6661, 8000, 8088, 8443, 9090,
  15641-15645, 18000, 17201-17202, plus its Docker services.
- **pop-os:** 22 and the usual desktop services; 11111 is free; 26656-26658 are the
  live 9mint chain (`euro-9mint-1`, home `~/.local/share/9mint-euro`). The test may
  write transactions to it but must not restart, reconfigure or remove it.

## Risks and open questions

1. **`/transport/orleans` is the largest unknown.** The swarm contract is
   specification-only. The adapter must confirm that Orleans 10.3.1's
   `IConnectionFactory`/`ClientOutboundConnectionFactory` can be backed by a
   non-seekable 9P file without introducing a native framing layer, and that the
   one-read/one-write, flush-barrier and EOF rules are preserved.
2. **AAN user sessions need the dp9ik redesign.** Node AAN can proceed; user AAN
   (`@FOG_V1_AAN01`-`AAN06`, `AAN08`-`AAN10`) must not be claimed until
   `Authentication.md`'s dp9ik profile replaces `fog-auth-v1`.
3. **Live-chain writes are shared and permanent.** Tests may write to
   `euro-9mint-1`, but a membership transaction commits for everyone and cannot be
   rolled back. Every test uses a dedicated `cluster_id` and test DIDs; no production
   DID or secstore record is touched. `member_delete_all` is scoped to the test
   cluster and signed by `FogClusterOwner`; teardown removes only test rows. did9pfs
   is unauthenticated, so its test endpoint is restricted to the three Yggdrasil
   peers even though the chain validates every transaction. This is now a
   high-severity risk, not a convenience.
4. **The store is an external chain.** Fog hosts are not validators. The six
   `euro-9mint-1` validators, their Go/ABCI processes and their native-TCP p2p are the
   chain operator's; a Fog host runs did9pfs (or connects to one) and depends on the
   chain's availability. Consensus traffic is an accepted exception to the swarm's
   9P-only claim; the Fog-to-store path is 9P.
5. **Off-chain liveness and death detection.** There is no `IAmAlive` on chain.
   Orleans silo-to-silo probes are the liveness mechanism, and a crashed silo cannot
   sign its own death (only a DID's own key updates its document), so a surviving
   Active silo must sign `member_dead`. Probe trust, partition behavior and
   death-detection latency are test targets.
6. **DID/Orleans impedance.** Orleans keys rows by `SiloAddress`, not a DID, and its
   `TableVersion` is global while `(epoch, revision)` is per-row. The adapter needs
   the address-to-DID index and the app-maintained membership counter; neither is
   free. A rotation or revocation removes the row, not a 9mint validator (Fog has
   none).
7. **Live-chain scope and teardown.** The chain runs on pop-os's 26656-26658 and
   `~/.local/share/9mint-euro`; the test may add transactions but must not restart,
   reconfigure or remove it. `member_cleanup` and `member_delete_all` require the
   `FogClusterOwner` role; teardown is by test `cluster_id`. A wrong `delete-all`
   would erase another cluster's membership.
8. **Memory grain storage cannot show state survival.** Either label (c) as
   reactivation only, or land the 9P-backed storage slice first. Do not use SQLite
   or Postgres to shortcut it; that is the superseded Storage.md design and the
   swarm contract rejects it.
9. **edward is small and rentonsoftworks is far.** Keep the chain and silo timeouts
   measured rather than guessed, record the 48 ms path in (d), and account for the
   did9pfs process on a 2-core host (the 9mint validators run elsewhere).
10. **Ports and privilege.** 564 is unavailable; use 11111. No sudo on any host;
    everything under `~/fog-cluster`. The three hosts' existing services above stay
    untouched.

## Next commits (after approval)

1. **This proposal** (specification only).
2. **Red tests:** the profile scenarios as real Reqnroll bindings, plus an
   in-process but real-networking two-silo harness over TCP/TLS on loopback for
   slices 1-3, covering (b) and (c); no `TestingHost` in-memory transport for the
   transport tests. The membership tests use the live chain with a test
   `cluster_id` and test DIDs; there is no private chain.
3. **Implementation:** the silo host, the DID-anchored membership adapter and the
   secstorechain/did9pfs membership extension, the `/transport/orleans` channel and
   the AAN node profile, in the slice order above.
4. **Deployment:** self-contained `linux-x64` publish, `rsync` to
   `~/fog-cluster` on each host, `systemd --user` units, then run (a)-(e) and
   report the evidence, including the negative controls (no native Orleans
   listener; kernel read fails when the mount is removed).
