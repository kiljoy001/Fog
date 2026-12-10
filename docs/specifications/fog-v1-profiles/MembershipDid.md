# Orleans membership over the 9mint chain, anchored by silo DIDs

Status: proposed amendment, revised to the owner's decisions of 2026-12-10. It
**supersedes in part** [Membership.md](Membership.md): the single control host, its
ephemeral boot-bound table and the LibTab `fogmemberop-v1` encoding are replaced by the
9mint-backed store below. The eight `IMembershipTable` methods, the `IGatewayListProvider`
contract, the pinned Orleans 10.3.1 field mapping, the enum and time rules, and the distinction
between "conflict" and "provider unavailable" remain the adapter's contract; this document maps
them onto the chain.

No code in this change. The 9mint, secstorechain, did9pfs and didctl behaviour cited here was
read from the owner's repositories and is not modified:
[9mint](https://github.com/kiljoy001/9mint) (Tendermint Core v0.34.24 fork, native Plan 9) and
[secstorechain](https://github.com/kiljoy001/secstorechain) (ABCI app, `app/did.go`,
`app/tx.go`, `app/hybrid_pq.go`, `cmd/did9pfs`, `cmd/didctl`, `cmd/didgateway`).

## The owner's decisions

1. A silo's identity and address are a DID `service` entry of type `FogSilo9P`. The
   cluster-owner role is a `FogClusterOwner` service entry. The chain app does not change for
   these: every service entry carries both an `https://` URL (the didgateway URL for that DID)
   and a Yggdrasil `200::/7` address, and Fog uses only the Yggdrasil one.
2. Heartbeats are traditional Orleans silo-to-silo probes, off-chain. There is **no
   `IAmAlive` on chain at all**. The Yggdrasil address is in the DID, so machines know who and
   where they are.
3. Cluster administration (`cleanup`, `delete-all`) is authorized by the `FogClusterOwner`
   role.
4. Validators are 9mint's existing six nodes (`euro-9mint-1`). There is **no Fog validator and
   no fourth-validator step**. Tests may write to the live chain; the owner has accepted that,
   and it costs nothing.
5. **No keyfs.** DIDs replace passwords. There is no keyfs record or `/keyfs` path in this
   design.
6. Membership status and generation use **Option A** below. New chain transaction types
   (`member_join`, `member_status`, `member_dead`) are signed by a silo's own DID key and
   checked against the DIDs: join is self-signed by the joining DID, while status and death
   are signed by any Active silo. They are written only on join, leave and death. Only a DID's
   own key can update its own document (`app/did.go`: "signing key is not the current DID
   key"), so a crashed silo cannot sign its own death; the silos that detect it must.

## Identity: `FogSilo9P` and `FogClusterOwner`

Each silo has one `did:9mint:<silo>` identity, for example `did:9mint:pop-os`,
`did:9mint:edward`, `did:9mint:renton`. The identifier accepts the app's existing `validIdent`
grammar (letters, digits, `.`, `_`, `-`, `@`; at most 64 bytes), so the host names are valid.

The DID document is the app's fixed `DIDDocument` struct (`app/did.go`). **Unknown top-level
fields are silently dropped** by `json.Unmarshal`, so a custom `role` or `fog` field would
vanish. Roles and addresses therefore go in `service`, which the struct does keep:

```json
{
  "id": "#fog-silo",
  "type": "FogSilo9P",
  "serviceEndpoint": [
    "https://didgateway.example/did/9mint/pop-os",
    "tcp://[200:9caf:5f08:1800:dafd:3924:b47:4a7f]:11111"
  ]
}
```

```json
{
  "id": "#fog-owner",
  "type": "FogClusterOwner",
  "serviceEndpoint": [
    "https://didgateway.example/did/9mint/fog-owner",
    "tcp://[200:9caf:5f08:1800:dafd:3924:b47:4a7f]:11111"
  ]
}
```

- `FogSilo9P` is the silo's identity and address. Its second endpoint is the 9P endpoint:
  the Yggdrasil address and port 11111 (the port the probes found open on all three hosts).
  Its first endpoint is the didgateway URL for that DID. The app's
  `validateDualHomedService` requires at least one non-Yggdrasil `https` endpoint and one
  `200::/7` address; this shape satisfies it without an app change. Fog dials **only** the
  Yggdrasil endpoint; the didgateway URL is the required HTTPS half and is never the silo
  transport.
- `FogClusterOwner` is a role marker, not an address Fog dials. Any DID whose document holds
  this service entry may sign `member_cleanup` and `member_delete_all`. It carries the same
  two-endpoint shape because the app requires it; its Yggdrasil half can be the owner's own
  control endpoint and is not used for membership traffic.
- **No app change for the DID shape.** `app/did.go`'s validator accepts both entries as they
  are. The membership transaction types below are app state, not DID fields; they are the new
  app extension.
- **Keys.** The DID document carries one `HybridEd25519MLDSA65_2026` verification method: the
  Ed25519 and ML-DSA-65 public keys. The silo's DID key is separate from the 9mint validator
  key. The DID key signs membership transactions; the validator key signs consensus votes. A
  Fog silo is **not** a validator (decision 4), so the validator key belongs to the existing
  9mint node and is not part of a Fog silo's identity.
- **Address binding.** A membership row's `address` is the `tcp://` Yggdrasil endpoint of the
  signer/target's `FogSilo9P` entry. A row cannot introduce an endpoint the DID does not
  publish, and the adapter cannot learn an endpoint from an attach request.

## The store as 9P: the did9pfs surface

`did9pfs` already serves `/status`, `/submit` and `/dids/<id>`. The amended store adds:

| Path | Mode | Content |
| --- | --- | --- |
| `/status` | 0444 | chain id, node id, height, app hash, block time, catching up (existing) |
| `/submit` | 0666 | write a signed membership/DID JSON transaction; read the last result (existing shape) |
| `/dids/<id>` | 0444 | the committed DID document (existing) |
| `/membership` | 0444 | `{height, app_hash, version, etag, rows:[...]}` at one committed height |
| `/membership/<did>` | 0444 | one `fogmember-v2` row with its row etag |

Every read is an ABCI query at a committed height, so a listing and the rows it names are one
snapshot. The membership adapter connects to did9pfs over 9P (local loopback, or a designated
chain endpoint), never to Tendermint RPC directly. The chain's RPC stays private. There is no
`/keyfs` path (decision 5).

## The row

`fogmember-v2` keeps the semantic fields of `Membership.md`'s `fogmember-v1` and adds the DID
anchor. It is JSON on the chain (the app's existing transaction envelope), not the LibTab
encoding:

```json
{
  "did": "did:9mint:pop-os",
  "address": "tcp://[200:9caf:5f08:1800:dafd:3924:b47:4a7f]:11111",
  "generation": 1,
  "status": "Active",
  "proxy_port": 11111,
  "host_name": "pop-os",
  "silo_name": "pop-os",
  "role_name": null,
  "update_zone": 0,
  "fault_zone": 0,
  "start_ticks": "639000000000000000",
  "status_ticks": "639000000000000000",
  "epoch": 1,
  "revision": 1,
  "evidence": []
}
```

- `did` is the row identity and the only key.
- `address` is the DID's `tcp://` `FogSilo9P` endpoint and must match the document.
- `generation` is the Orleans activation generation, fresh on each silo start; a collision is a
  failed join, never an alias.
- `status` is exactly `None`, `Created`, `Joining`, `Active`, `ShuttingDown`, `Stopping` or
  `Dead`, by enum name.
- `proxy_port` is the same 9P port (11111) for an Active gateway, or 0.
- `start_ticks` and `status_ticks` are .NET ticks converted from the committed block time; no
  client clock orders them.
- `epoch` / `revision` are the row's monotonic CAS and its opaque row etag
  (`did@epoch.revision`). A new value must be strictly greater than the committed one.
- `evidence` records how a `Dead` or `ShuttingDown` status was decided: the signer DID and the
  block time. It replaces the suspect-vote list for this store; Orleans's live suspect list is
  probe-driven and off-chain.

The app maintains a table header: `membership_version` (an int32 advanced once per committed
membership mutation) and `membership_etag` (a hash of the canonical membership state). This is
**Option A**: the row CAS is `(epoch, revision)`; Orleans's global `TableVersion` is the
app-maintained counter, not the chain height; the chain height/app hash is the snapshot
identity.

## Transactions

The app's v2 envelope (`app/tx.go`) gains these membership operations alongside
`did_put`/`did_rotate`/`did_revoke`:

| Op | Signer | Effect |
| --- | --- | --- |
| `member_join` | the joining silo's own DID | row must be absent; validate the DID's `FogSilo9P` endpoint and fields; commit status `Joining`/`Active` and the generation at the new `(epoch, revision)`; advance `membership_version` |
| `member_status` | any Active silo's DID (the target may sign its own graceful leave) | row must exist and not be Dead; change status (and optionally generation) with a strictly greater `(epoch, revision)`; advance the header |
| `member_dead` | any Active silo's DID | row must exist and not already Dead; mark `Dead` with `evidence` (signer DID, block time); the target's key is not required; advance the header |
| `member_cleanup` | a DID with `FogClusterOwner` | remove only Dead rows whose evidence is before the cutoff; one header advance |
| `member_delete_all` | a DID with `FogClusterOwner` | clear the rows for the configured `(service_id, cluster_id)`; one header advance; never another cluster |

- **Why the signer rule is not the DID rule.** `checkDIDTx` in `app/did.go` requires a
  `did_rotate`/`did_revoke` to be signed by the document's **current** hybrid key. A crashed
  silo cannot do that, so it cannot mark itself Dead. The membership ops are a separate app
  path: the app checks the **signer's DID** (exists, not revoked; for `member_status` and
  `member_dead`, its own membership row is Active) and the **target's DID** (exists, not
  revoked). This is the reason the new tx types exist instead of reusing `did_revoke`.
- `member_join` is the one self-signed case: the joining silo is not yet Active, so it signs
  with its own DID and the app checks the DID and service endpoint. A join for a DID that
  already has a row is a conflict.
- A dead row is not resurrected by `member_status`; a returning silo must `member_join` with a
  fresh generation and a strictly greater `(epoch, revision)`.
- Every membership transaction is validated in both `CheckTx` and `DeliverTx`; a rejected
  transaction has no effect. The signed payload binds the signer DID, target DID, operation,
  row bytes (through SHA-384) and version, so a mempool replay or payload swap fails.
- `member_cleanup` and `member_delete_all` are not silo actions. They require a signer whose
  DID document holds `FogClusterOwner`; their signer need not have an Active membership row.

## Mapping the eight methods and the gateway provider

| Orleans method | Chain mapping | Fit |
| --- | --- | --- |
| `InitializeMembershipTable(bool tryInit)` | Verify the live chain's `/status` chain id and the configured `(service_id, cluster_id)`; the table exists because the chain and the membership app state exist. `tryInit` never creates a chain. Returns the header version/etag. | **Partial.** Runtime table creation is replaced by the chain; there is no control boot and no empty-table reset. |
| `ReadRow(SiloAddress)` | Resolve the address to a DID through the row index, then query `/membership/<did>`. Missing row is zero entries, not a fabricated member. | Fits, with the reverse index below. |
| `ReadAll()` | Query `/membership`; one committed snapshot with height, app hash, header version and all rows. | Fits. |
| `InsertRow(entry, TableVersion)` | `member_join`, signed by the row's DID; address must match the DID's `FogSilo9P` endpoint; row must be absent. True on commit, false on a stale/conflicting row. | Fits; the expected table version is advisory under Option A. |
| `UpdateRow(entry, etag, TableVersion)` | `member_status` (or `member_dead` when the status is Dead), signed by an Active silo; expected row etag is `did@epoch.revision`; new version strictly greater; address binding re-checked. | Fits, but the signer may not be the target DID. |
| `UpdateIAmAlive(entry)` | **No chain write.** The adapter updates local probe state; Orleans's silo-to-silo probes are the liveness mechanism. A revoked or removed DID is a no-op, not a resurrection. | **Off-chain by decision.** There is no `IAmAlive` transaction and no block-time coupling. |
| `CleanupDefunctSiloEntries(beforeDate)` | `member_cleanup` with the cutoff, signed by a `FogClusterOwner` DID; removes only Dead rows whose evidence is before it; one header advance. | Fits, with the role. |
| `DeleteMembershipTableEntries(clusterId)` | `member_delete_all` for the configured `(service_id, cluster_id)`, signed by a `FogClusterOwner` DID. | Fits, but it is chain-level and permanent; scope it to the test cluster id and never to another cluster. |
| `IGatewayListProvider.GetGateways()` | Query Active rows; return `gwy.tcp://[<ygg>]:11111/<generation>` for each `proxy_port == 11111` and a published `FogSilo9P` endpoint. The custom connection factory resolves that to the 9P/AAN endpoint; no native gateway listener. | Fits. `MaxStaleness` is the probe/poll interval; a failed refresh is unavailable, not an empty list. |

The adapter never opens a native Orleans silo or gateway socket and never opens a database
connection. The only listening endpoint a Fog silo owns is its 9P endpoint; did9pfs and the
existing 9mint node are separate processes with their own ports.

## Where the mapping does not fit

1. **`(epoch, revision)` is per-row; Orleans's `TableVersion` is global.** Under Option A the
   row etag is `did@epoch.revision` and the global `TableVersion` is the app's
   `membership_version` counter, advanced once per committed membership mutation, with
   `membership_etag` the state hash. The chain height/app hash identifies the snapshot, not the
   Orleans version. `Membership.md`'s "current + 1" applies to the counter, and a reader that
   sees a larger version after a block must accept it and let the row CAS decide.
2. **Orleans knows a `SiloAddress`, not a DID.** `ReadRow` and the suspect/update paths take
   `(IP, port, generation)`. The adapter keeps a reverse index `([ygg], port, generation) ->
   did` built from Active rows, refreshed with the gateway list. Two DIDs publishing the same
   address is a configuration error and fails the row. An address change is a new row or a
   revocation, not an in-place edit another DID can perform.
3. **A crashed silo cannot sign its own death.** This is why `member_dead` is signed by a
   surviving Active silo and why the app's DID-rotation rule ("signing key is not the current
   DID key") cannot be reused. The app must authorize a non-target signer for
   `member_status`/`member_dead`; that is a new authorization rule, not a DID-document change.
4. **No on-chain liveness.** `UpdateIAmAlive` has no chain effect. The adapter's
   `IAmAliveTime` comes from local probe state, and the row's status changes only on join,
   leave or a survivor's death decision. A partitioned silo's local time is stale, which is
   correct: the probes, not a chain timestamp, decide.
5. **Control boot versus chain identity.** `Membership.md` makes the table ephemeral per
   control boot; the live chain is durable and identified by `chain_id` + genesis hash. A
   restart does **not** empty the table; a new table is a new `(service_id, cluster_id)` in the
   same chain. `@FOG_V1_MEM09` changes meaning accordingly.
6. **`DeleteMembershipTableEntries` is chain-level and permanent.** The live chain is shared;
   the operation must be scoped to the configured cluster id and signed by a
   `FogClusterOwner`. It is not a routine silo action.
7. **Membership eviction is not validator eviction.** A Fog silo is not a validator (decision
   4). Revoking its DID removes it from Orleans's membership; the six 9mint validators are
   untouched. The chain's own validator changes are the chain operator's business.
8. **`CleanupDefunctSiloEntries` evidence times.** Orleans passes a `DateTimeOffset`; the chain
   has block time. The app records the block's observed time and uses it for ordering and
   cleanup. A client clock is evidence, not authority.
9. **`TableVersion.Version` is int32.** The app's membership counter is int32 and fails closed
   at `2147483647`; it never wraps. The chain height is int64 and is not used as the version
   for this reason.

## Heartbeats: off-chain

Liveness is traditional Orleans silo-to-silo probing. The chain carries **only** join, status
and death records; it never carries `IAmAlive`.

- A silo's `IAmAlive`/probe target is its `FogSilo9P` Yggdrasil endpoint. The DID tells the
  other silos who and where it is; no chain read is needed to find it.
- `UpdateIAmAlive` updates local probe state and returns success without a transaction. The
  adapter reports the local probe time as `IAmAliveTime`; it does not invent a chain write.
- A silo that stops responding is marked `Dead` by a **surviving Active silo's**
  `member_dead` transaction, with the detector and block time as evidence. The crashed silo
  never signs.
- This removes the earlier block-time-assumption problem: there is no heartbeat per block, no
  chain growth from heartbeats, and no liveness latency tied to `timeout_commit`.
- A graceful leave is `member_status` (ShuttingDown/Stopping/Dead) signed by the leaving silo
  while it is still Active; a crash is `member_dead` signed by a survivor.

## Rotation, revocation and eviction

- **Rotate (`did_rotate`).** A new hybrid key replaces the verification method, signed by the
  old key, with a strictly greater `(epoch, revision)`. For membership, the old row is
  **evicted**: the rotated DID must `member_join` again with a fresh `(epoch, revision)` and a
  fresh generation; the old row is marked Dead/removed. The adapter does not silently follow a
  rotated key.
- **Revoke (`did_revoke`).** The document is permanently revoked. The row is Dead/removed and
  the DID can never be admitted again; a new key means a new DID. An insert, status or death
  record for a revoked DID is rejected, not resurrected.
- **Consensus.** Neither operation changes the 9mint validator set. The six validators are the
  chain operator's; a Fog silo's DID has no validator role (decision 4).

## Fault tolerance, stated honestly

The chain is the existing live `euro-9mint-1` cluster: **six validators**. With 6 validators,
more than two-thirds is 5, so the chain tolerates **one** validator failure (one down gives
5/6; two down gives 4/6, which is not more than two-thirds, so no block commits). The Fog
silos are **not** validators; the three-host test does not add a fourth validator and does not
change the chain's six. A Fog silo's death does not reduce the chain's quorum; the chain's
availability is the chain operator's responsibility.

What that means for the test:

- Killing edward's Fog silo leaves the chain's six validators intact, so the chain keeps
  committing and the membership records can still be written.
- If the chain itself loses more than one validator, membership writes stop even though the
  Fog silos are alive. The acceptance report must distinguish "Fog silo down" from "chain
  quorum lost".
- No Fog test stops a live chain validator; the chain fault budget belongs to its operator.

## Tests on the live chain

The owner has approved test writes to the live chain, so there is no private chain, no new
genesis and no Fog validator.

- **Identity isolation.** Tests use a dedicated `cluster_id` (for example
  `fog-cluster-test`) and their own test silo DIDs. They never write to the chain's own
  production DIDs or secstore records.
- **Endpoint.** The membership adapter talks to did9pfs over 9P. Run one did9pfs on pop-os
  against the live RPC (`127.0.0.1:26657`), exposed on the Yggdrasil address at port 5649
  (open and reachable on all three hosts); the three silos read and write that one endpoint.
  It does not create a chain, and the existing 9mint node and `secstoreapp` are not restarted
  or reconfigured. did9pfs is unauthenticated, so the test endpoint is restricted to the three
  Yggdrasil peers; the chain still validates every signed transaction.
- **Writes.** `member_join`/`member_status`/`member_dead` are normal test traffic and cost a
  transaction each. `member_cleanup` and `member_delete_all` are used only with the
  `FogClusterOwner` role and only for the test `cluster_id`.
- **Teardown.** Remove the test cluster's membership rows with `member_delete_all` (owner
  role, test cluster id) and optionally revoke the test DIDs. The chain, its genesis, its
  validator keys and its production records are never deleted.
- **Evidence.** The acceptance report records the live chain id, height and app hash at the
  start and end, the test cluster id, and the transaction heights for each membership write.

## Scenario impact

| Scenario | Change |
| --- | --- |
| `@FOG_V1_MEM01` | The table already exists on the live chain; `InitializeMembershipTable` verifies it and returns the header version/etag. There is no control boot or runtime table creation. Rewrite. |
| `@FOG_V1_MEM02` | The insert race is a consensus race; the row CAS is `(epoch, revision)`; the global version is the app counter (Option A). Rewrite the expected-version wording. |
| `@FOG_V1_MEM03` | Same CAS, plus the DID/address binding and the signer rules. Rewrite. |
| `@FOG_V1_MEM04` | ReadRow/ReadAll are ABCI queries at a committed height; still coherent. Keep, with the snapshot envelope. |
| `@FOG_V1_MEM05` | There is no on-chain `IAmAlive`; the scenario asserts no chain write, local probe state, and a survivor-signed `member_dead`. Rewrite. |
| `@FOG_V1_MEM06` | Cleanup is a `FogClusterOwner` transaction; the cutoff uses block time. Rewrite the signer and time source. |
| `@FOG_V1_MEM07` | Authorization is DID/role-anchored: join is self-signed, status/dead are any Active silo, cleanup/delete are `FogClusterOwner`; a revoked DID is refused. Rewrite. |
| `@FOG_V1_MEM08` | Gateways are Active DIDs' `FogSilo9P` Yggdrasil endpoints; the URI carries the generation. Keep, with the service lookup. |
| `@FOG_V1_MEM09` | A restart no longer empties the table; the chain identity is `chain_id` + the test cluster id. Rewrite. |
| `@FOG_V1_MEM10` | Malformed DID/membership records and unmapped enums still fail closed; add DID, service-entry and signer defects. Keep, extended. |
| `@FOG_V1_MEM11` | Every public field still round-trips; add DID, address, generation, epoch, revision and evidence. Keep, extended. |
| `@FOG_V1_AAN*`, `@FOG_V1_TX*` | Unaffected by the membership store; AAN and the record core keep their own contracts. |

The feature file `Membership.feature` is not edited here; its step bindings must be rewritten
with this mapping when the membership slice lands.

## Remaining implementation details (not open policy)

1. The exact JSON field names for `fogmember-v2` and the `member_*` transactions, and whether
   `evidence` is a list or a single object.
2. The didgateway URL form for `FogSilo9P`/`FogClusterOwner` (per-DID path), as long as it is
   an `https://` URL and the Yggdrasil half remains the only endpoint Fog dials.
3. How the adapter sources `IAmAliveTime` from local probe state and when it reports a silo
   unavailable without a chain write.
