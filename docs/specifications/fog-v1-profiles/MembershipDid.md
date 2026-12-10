# Orleans membership over the 9mint chain, anchored by silo DIDs

Status: proposed amendment. It **supersedes in part**
[Membership.md](Membership.md): the single control host, its ephemeral boot-bound table and the
LibTab `fogmemberop-v1` transaction encoding are replaced by the 9mint-backed store below. The
eight `IMembershipTable` methods, the `IGatewayListProvider` contract, the pinned Orleans
10.3.1 field mapping and the distinction between "conflict" and "provider unavailable" remain
the adapter's contract; this document maps them onto the chain.

No code in this change. The 9mint, secstorechain, did9pfs and didctl behaviour cited here was
read from the owner's repositories and is not modified:
[9mint](https://github.com/kiljoy001/9mint) (Tendermint Core v0.34.24 fork, native Plan 9) and
[secstorechain](https://github.com/kiljoy001/secstorechain) (ABCI app, `app/did.go`,
`app/tx.go`, `app/hybrid_pq.go`, `cmd/did9pfs`, `cmd/didctl`, `cmd/didgateway`).

## What changed and why

The architecture's replicated store is now a 9mint chain whose ABCI app holds secstore, keyfs
and the Orleans membership table, reached from Fog over 9P the `did9pfs` way (see
[the architecture](../fog-architecture/README.md#the-replicated-store-accounts-and-the-cluster)).
The membership table must therefore be expressed in that app's terms:

- a silo is a `did:9mint` identity, not a bare `(IP, port, generation)` tuple;
- its address is a 9P service endpoint published in the DID document;
- a row change is a signed chain transaction, ordered by Tendermint consensus;
- the row's `(epoch, revision)` is the compare-and-swap token, replacing the control host's
  mutable row etag;
- the chain's committed order and its application hash replace a single host's mutable table
  version, with the caveat in [Where the mapping does not fit](#where-the-mapping-does-not-fit).

The original `Membership.md` remains the API reference: its eight method table, field list,
enum names, time encoding and "conflict is not unavailability" rule still apply. Only the
store and the wire encoding change.

## Identity: the silo DID

Each silo has one `did:9mint:<silo>` identity, for example `did:9mint:pop-os`,
`did:9mint:edward`, `did:9mint:renton`. The identifier accepts the app's existing
`validIdent` grammar (letters, digits, `.`, `_`, `-`, `@`; at most 64 bytes), so the three
host names are valid.

- **Keys.** The DID document carries one `HybridEd25519MLDSA65_2026` verification method: the
  Ed25519 and ML-DSA-65 public keys. A membership transaction is signed with both, as
  `app/tx.go`'s v2 `SignHybrid` already does. The app checks the hybrid pair against the
  document's current method (`checkDIDTx`), so a classical-only forger cannot substitute a
  fresh ML-DSA key.
- **Key custody.** The silo's DID key is separate from its Tendermint validator key. The DID
  key signs membership, keyfs and secstore transactions; the validator key signs consensus
  votes. A compromise of one does not authorise the other. For the test, the DID key is a
  `didctl` `euro-factotum-key-v1` keyfile under `~/fog-cluster/certs/did/` (encrypted,
  mode 0600); the validator key stays in the 9mint node home under `~/fog-cluster/chain/`.
- **Service endpoint.** The DID document publishes the silo's 9P endpoint as a service entry:

  ```json
  {
    "id": "#fog-silo",
    "type": "FogSilo9P",
    "serviceEndpoint": [
      "https://pop-os.fog/fog/silo",
      "tcp://[200:9caf:5f08:1800:dafd:3924:b47:4a7f]:11111"
    ]
  }
  ```

  The `tcp://` entry with the Yggdrasil address and port 11111 is the membership address; it is
  the port the probes found open on all three hosts. The `https://` entry is the DID document's
  required non-Yggdrasil half. The app's current `validateDualHomedService` (in
  `app/did.go`) accepts exactly this shape: one non-Yggdrasil `https` endpoint and one
  `200::/7` endpoint. No app change is needed for the shape itself; a silo-specific rule that
  the `tcp://` entry must have port 11111 and no path is a small addition.
- **Address binding.** The membership app checks that a row's `address` equals the `tcp://`
  endpoint of the signer's current DID document. A row cannot introduce an endpoint the DID
  does not publish, and the adapter cannot learn an endpoint from an attach request. This is
  the DID analogue of `Membership.md`'s "table entries cannot introduce unconfigured
  destinations".

## The store as 9P: the did9pfs surface

`did9pfs` already serves `/status`, `/submit` and `/dids/<id>`. The amended store adds:

| Path | Mode | Content |
| --- | --- | --- |
| `/status` | 0444 | chain id, node id, height, app hash, block time, catching up (existing) |
| `/submit` | 0666 | write a signed membership/keyfs/DID JSON transaction; read the last result (existing shape) |
| `/dids/<id>` | 0444 | the committed DID document (existing) |
| `/membership` | 0444 | `{height, app_hash, version, etag, rows:[...]}` at one committed height |
| `/membership/<did>` | 0444 | one `fogmember-v2` row with its row etag |
| `/keyfs/...` | defined with the keyfs slice | keyfs records; not part of this membership amendment |

Every read is an ABCI query at a committed height, so a listing and the rows it names are one
snapshot. The membership adapter connects to did9pfs over 9P (local loopback on each host, or a
designated chain endpoint), never to Tendermint RPC directly. The chain's RPC stays private.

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
  "alive_ticks": "639000000000000000",
  "epoch": 1,
  "revision": 1,
  "suspects": []
}
```

- `did` is the row identity and the only key.
- `address` is the DID's `tcp://` `FogSilo9P` endpoint and must match the document.
- `generation` is the Orleans activation generation, fresh on each silo start; a collision is a
  failed join, never an alias.
- `status` is exactly `None`, `Created`, `Joining`, `Active`, `ShuttingDown`, `Stopping` or
  `Dead`, by enum name.
- `proxy_port` is the same 9P port (11111) for an Active gateway, or 0.
- `start_ticks` / `alive_ticks` are .NET ticks. The app stores the block's observed time
  alongside them; a client clock is evidence, never the ordering authority.
- `epoch` / `revision` are the row's monotonic CAS and its opaque row etag
  (`did@epoch.revision`). A new value must be strictly greater than the committed one.
- `suspects` is an ordered list of `{target_did, suspector_did, vote_ticks}`. The target must
  be the row's DID; the suspector must be a current Active DID. Duplicate ordinals or gaps
  fail, as in `Membership.md`.

The app also maintains a small table header: `membership_version` (an int32 advanced once per
committed membership mutation) and `membership_etag` (a hash of the canonical membership
state). The header, not the chain height, is the Orleans `TableVersion`; see below.

## Transactions

The app's existing v2 envelope (`app/tx.go`) gains membership operations alongside
`did_put`/`did_rotate`/`did_revoke`:

| Op | Signer | Effect |
| --- | --- | --- |
| `member_insert` | the row's DID | row must be absent; validate DID document, address binding, fields; commit at the new `(epoch, revision)`; advance `membership_version` once |
| `member_update` | the row's DID | row must exist and not be revoked; new `(epoch, revision)` strictly greater; validate as above; advance the header |
| `member_suspect` | an Active DID | append or replace a suspect vote for the target; bound the list; no `(epoch, revision)` change to the target row, but a header advance |
| `member_alive` | the row's DID | see [IAmAlive](#iamalive); update only the alive evidence, never status, votes or the row CAS |
| `member_cleanup` | an admin DID (or any Active DID for the test) | remove only Dead rows whose effective time is before the cutoff; one header advance |
| `member_delete_all` | the cluster admin DID | clear the rows and votes; one header advance; requires the drained condition; disabled in ordinary runs |

Every membership transaction is validated in both `CheckTx` and `DeliverTx`, as the app already
does for `put` and the DID ops. A rejected transaction has no effect. The signed payload binds
the DID, the operation, the row bytes (through SHA-384), the keys and the version, so a
mempool replay or a payload swap fails.

`member_alive` is the one operation that cannot use the normal `(epoch, revision)`
strictly-greater rule without turning every heartbeat into a version bump. Its treatment is
deliberate; see below.

## Mapping the eight methods and the gateway provider

| Orleans method | Chain mapping | Fit |
| --- | --- | --- |
| `InitializeMembershipTable(bool tryInit)` | Verify `/status`'s chain id and genesis hash identify the configured `(service_id, cluster_id)` and that `/membership` exists. The table is created at genesis, not by the adapter; `tryInit` never creates a chain. Returns the header version/etag. | **Partial.** Runtime table creation is replaced by chain genesis. A new table is a new chain, not a new control boot. |
| `ReadRow(SiloAddress)` | Resolve the address to a DID through the row index, then query `/membership/<did>`. Missing row is zero entries, not a fabricated member. | Fits, but Orleans gives IP:port, not a DID; the adapter needs the reverse index described below. |
| `ReadAll()` | Query `/membership`; one committed snapshot with height, app hash, header version and all rows/votes. | Fits. The snapshot is coherent by construction. |
| `InsertRow(entry, TableVersion)` | `member_insert`, signed by the row's DID; address must match the DID's `FogSilo9P` endpoint; row must be absent. Return true on commit, false on a stale/conflicting row. | Fits; the expected table version is advisory (see mismatch 1). |
| `UpdateRow(entry, etag, TableVersion)` | `member_update`, signed by the row's DID; expected row etag is `did@epoch.revision`; new version must be strictly greater; address binding re-checked. | Fits. |
| `UpdateIAmAlive(entry)` | `member_alive` at a coarse cadence, or off-chain. Never changes status, votes or the row CAS; a revoked or removed DID is a no-op, not a resurrection. | **Does not fit a per-call write.** See [IAmAlive](#iamalive). |
| `CleanupDefunctSiloEntries(beforeDate)` | `member_cleanup` with the cutoff; removes only Dead rows whose max evidence is before it; one header advance. | Fits, with an admin/Active signer policy. |
| `DeleteMembershipTableEntries(clusterId)` | `member_delete_all` for the exact configured chain id, signed by the cluster admin DID, after the drained condition. | **Destructive and chain-level.** Disabled in ordinary runs; the test chain is disposable, a live chain is not. |
| `IGatewayListProvider.GetGateways()` | Query Active rows; return `gwy.tcp://[<ygg>]:11111/<generation>` for each `proxy_port == 11111` and a published endpoint. The custom connection factory resolves that to the 9P/AAN endpoint; no native gateway listener. | Fits. `MaxStaleness` is one block time or 5 s; a failed refresh is unavailable, not an empty list. |

The adapter never opens a native Orleans silo or gateway socket and never opens a database
connection. The acceptance audit is the same as `Membership.md`: the only listening endpoint is
the 9P endpoint (and did9pfs/Tendermint on their loopback or chain ports, which are not Orleans
endpoints).

## Where the mapping does not fit

1. **`(epoch, revision)` is per-row; Orleans's `TableVersion` is global.** The instruction to let
   `(epoch, revision)` stand in for both cannot be taken literally: two different silos can
   each be at revision 7, and Orleans's `InsertRow`/`UpdateRow` expect one global version and a
   `current + 1` transition. The workable mapping is:
   - **row etag** = `did@epoch.revision` (the actual CAS and the conflict test);
   - **table version** = the app's `membership_version` counter, advanced once per committed
     membership mutation, with `membership_etag` the state hash;
   - the chain's committed height/app hash is the authoritative snapshot identity, not the
     Orleans version.

   `Membership.md`'s "new version must equal current + 1" is enforced against the counter, not
   against a chain height. If two membership mutations commit in one block, the counter advances
   twice and a reader sees the later version; the adapter must accept a version greater than the
   one it read and let the row CAS decide, rather than treating a jump as a conflict. This is a
   small but real change to `Membership.md`'s concurrency wording.
2. **Orleans knows a `SiloAddress`, not a DID.** `ReadRow` and the suspect/update paths take
   `(IP, port, generation)`. The adapter keeps a reverse index `([ygg], port, generation) ->
   did` built from Active rows, refreshed with the gateway list. Two DIDs publishing the same
   address is a configuration error and fails the row. An address change (a new Yggdrasil
   address or port) is a new row/revocation, not an in-place edit that another DID can perform.
3. **`UpdateIAmAlive` frequency versus block time.** Orleans may call it every few seconds. A
   chain block per call is wrong: it grows the chain, competes with real membership changes, and
   makes liveness latency a function of block production. The recommendation is below.
4. **Control boot versus chain identity.** `Membership.md` makes the table ephemeral per control
   boot; a control restart creates an empty table and invalidates old etags. A chain is durable
   and identified by `chain_id` + genesis hash. A validator restart must **not** reset the
   table; a new table means a new chain. `@FOG_V1_MEM09` changes meaning accordingly.
5. **`DeleteMembershipTableEntries` is chain-level.** On a control host it clears a table; on a
   chain it would delete replicated state that may also hold secstore/keyfs records. It must be
   a separate admin transaction with the drained condition, and must be disabled in ordinary
   membership runs. The test chain is disposable; a live chain must refuse it.
6. **Membership eviction is not validator eviction.** Revoking a silo DID removes it from
   Orleans's membership. It does not remove the 9mint validator: that is a Tendermint validator
   update (`valset`/EndBlock), decided separately. In the test, stopping a revoked silo's 9mint
   process is an operator action; the chain does not do it.
7. **`CleanupDefunctSiloEntries` evidence times.** Orleans passes a `DateTimeOffset`; the chain
   has block time. The app records both the client-supplied ticks and the block's observed time,
   and uses the block time for ordering and cleanup. A client clock that is far ahead is
   evidence, not authority.
8. **`TableVersion.Version` is int32.** The app's membership counter is int32 and fails closed at
   `2147483647`; it never wraps. The chain height is int64 and is not used as the version for
   this reason.

## IAmAlive

**Recommendation: keep the per-call `IAmAlive` off-chain in V1, and put a coarse checkpoint
on-chain only for restart/recovery.** Reasons:

- Block time assumption: Tendermint 0.34 commits on `timeout_commit` (1 s default) and, with
  empty blocks enabled, keeps producing blocks with no transactions. A 5 s Orleans heartbeat per
  silo is one transaction every 5 s per silo, forever; a chain is not the right place for it.
  With `create_empty_blocks = false`, the chain would only produce blocks on real transactions,
  but then the height is not a clock and a missed heartbeat does not advance anything.
- What the table needs from liveness is a bounded failure detector, not a precise timestamp.
  The 9P/AAN control session and the Fog silo's own heartbeat are the primary evidence; the
  membership row needs only a coarse "last seen at height/time" checkpoint and a suspicion
  rule.
- Suggested cadence: `alive_checkpoint_ms = 30_000` (or every 30 blocks if empty blocks are
  enabled), coalesced so that at most one `member_alive` is submitted per interval per silo;
  mark a silo suspect after three missed checkpoints; mark it Dead after the membership
  timeout. A revived silo must re-insert/update with a fresh generation, not revive a Dead row.
- If an operator insists on every `IAmAlive` being on-chain, the block-time assumption must be
  stated in the runbook (block interval and commit latency) and the chain growth accepted. The
  adapter must still not let an alive write change status or the row CAS.

`UpdateIAmAlive` therefore returns success for the local checkpoint, and the chain write is the
coalesced `member_alive` (or none, if the checkpoint is off-chain). The adapter must not report
a failed chain write as a successful heartbeat; it reports the last committed checkpoint.

## Rotation, revocation and eviction

- **Rotate (`did_rotate`).** A new hybrid key replaces the verification method, with a strictly
  greater `(epoch, revision)`. The app requires the old key to sign the rotation, so a thief who
  only has the new key cannot rotate. For membership, the old row is **evicted**: the rotated DID
  must re-insert with a fresh `(epoch, revision)` and a fresh generation, and the old row is
  marked Dead/removed. The membership adapter does not silently follow a rotated key, because
  that would let a key change move an existing activation.
- **Revoke (`did_revoke`).** The document is permanently revoked. The row is Dead/removed and
  the DID can never be admitted again; a new key means a new DID. An `InsertRow`, `UpdateRow` or
  `UpdateIAmAlive` for a revoked DID is rejected, not resurrected.
- **Consensus.** Neither operation changes the Tendermint validator set. A revoked silo's
  validator remains until the operator submits a validator update and stops the process. The
  test report must say this explicitly.
- **Chain not the only copy.** The DID document is also served by `didgateway`/`did9pfs`; a
  revoked document is visible to anything that resolves the DID, which is the point.

## Fault tolerance, stated honestly

Tendermint tolerates `f` faulty validators out of `3f + 1`:

| Validators | Faults tolerated | What a single host loss does |
| --- | --- | --- |
| 3 (pop-os, edward, rentonsoftworks) | **0** | 2 of 3 is not more than 2/3, so the chain stops committing. Orleans may keep serving already-committed grains, but no membership, keyfs or secstore write commits, and a new silo cannot join. |
| 4 (the three hosts plus one extra validator) | **1** | 3 of 4 is more than 2/3, so the chain keeps committing and the failed validator catches up when it returns. |

The three-host acceptance test therefore adds a **fourth validator** (a non-silo process, for
example on pop-os or rentonsoftworks, with its own home and ports) before it claims (c). With
three validators, (c) may show Orleans serving requests from the two surviving silos, but it
must label the chain read-only and must not claim one-fault tolerance. The live
`euro-9mint-1` chain is a six-node cluster; it is not the test chain and its fault budget says
nothing about this one.

## The test chain

All tests use a **private** chain. The live `euro-9mint-1` chain (currently on
`127.0.0.1:26656-26658`, home `~/.local/share/9mint-euro`) is never touched: not its chain-id,
genesis, validator keys, app database, data directory, RPC, p2p or ABCI ports.

**Creation, under `~/fog-cluster` on each host:**

1. Build the binaries from the read-only checkouts into `~/fog-cluster/bin` (Go is installed on
   all three hosts):
   `9mint` from `cmd/tendermint`, `secstoreapp` and `did9pfs` from their `cmd/` directories.
2. Choose a private chain id, `fog-cluster-test-<UTC date>-<6 random hex>`, and a directory
   `~/fog-cluster/chain/<chain-id>/`.
3. `9mint testnet --v 4 --o ~/fog-cluster/chain/<chain-id> --p2p-port 36656
   --populate-persistent-peers=false` creates four node homes with validator keys and a genesis
   document. Rewrite `chain_id` in every `genesis.json` to the private id; set a fixed
   `genesis_time`; set `app_state` to
   `{"devices":[...],"hybrid_devices":[...],"service_id":"fog","cluster_id":"<chain-id>"}`.
   `service_id`/`cluster_id` are the Orleans identifiers and are part of the app's state for
   this amendment; the current `secstoreapp` only reads `devices`/`hybrid_devices`, so this is
   an app extension to add with the membership slice.
4. Set each node's `config.toml`: `p2p.laddr = "tcp://0.0.0.0:36656"`,
   `rpc.laddr = "tcp://127.0.0.1:36657"`, `proxy_app = "tcp://127.0.0.1:36658"`, and
   `persistent_peers` to the other nodes' `ID@[<yggdrasil>]:36656` (IDs from
   `9mint show-node-id --home <node>`). Keep the RPC and ABCI loopback-only.
5. Start, per host: `secstoreapp -addr tcp://127.0.0.1:36658 -home
   ~/fog-cluster/chain/<chain-id>/appN`, then `9mint node --home .../nodeN --proxy_app
   tcp://127.0.0.1:36658`, then `did9pfs -listen 127.0.0.1:5649 -rpc
   http://127.0.0.1:36657`. The fourth validator runs on one host with a second home and
   distinct ports (for example 37656/37657/37658).
6. Register the silo DIDs: `didctl keygen`, then `did_put`/`did_rotate` for
   `did:9mint:pop-os`, `did:9mint:edward` and `did:9mint:renton`, each with the `FogSilo9P`
   service entry and the hybrid keys enrolled at genesis. Submit through the private chain's
   did9pfs, never the live gateway.

Ports 36656, 36657, 36658 and 5649 were probed on all three hosts and are open in every
direction; 26656-26658 are the live chain and are excluded. The chain's p2p is native TCP (not
9P), so 36656 must be reachable between the validators over Yggdrasil; it is.

**Teardown:**

- Stop `did9pfs`, `secstoreapp` and the 9mint processes for the private chain only.
- Remove only `~/fog-cluster/chain/<chain-id>` (and its logs/state under
  `~/fog-cluster/state/<chain-id>`), after checking the path starts with `~/fog-cluster/chain/`
  and the chain-id matches the private id. Never remove `~/.local/share/9mint-euro`, `~/.9mint`
  or any path outside `~/fog-cluster`.
- The owner's rule applies: confirm the exact path before deleting; a test chain is disposable,
  a live chain is not.

**Isolation checks before starting:** `chain_id != euro-9mint-1`; genesis hash differs from the
live chain's; RPC/p2p/ABCI ports are 36656-36658, not 26656-26658; the app DB is under the
private chain directory; the validator keys and DID keys are newly generated, not the live
ones. The acceptance report records the private chain id and genesis hash.

## Scenario impact

| Scenario | Change |
| --- | --- |
| `@FOG_V1_MEM01` | The table is created by chain genesis, not by `InitializeMembershipTable`; the identity is `chain_id` + genesis hash, not a control boot. Rewrite. |
| `@FOG_V1_MEM02` | The insert race is a consensus race; the row CAS is `(epoch, revision)`, and the header version is the app counter. Rewrite the expected-version wording. |
| `@FOG_V1_MEM03` | Same CAS, plus the DID/address binding and the hybrid signature. Rewrite. |
| `@FOG_V1_MEM04` | ReadRow/ReadAll are ABCI queries at a committed height; still coherent. Keep, with the snapshot envelope. |
| `@FOG_V1_MEM05` | `IAmAlive` is off-chain or a coarse checkpoint; the on-chain test asserts status/votes/CAS are unchanged and a removed DID is a no-op. Rewrite. |
| `@FOG_V1_MEM06` | Cleanup is an admin/Active transaction; the cutoff uses block time. Rewrite the signer and time source. |
| `@FOG_V1_MEM07` | Authorization is DID-anchored: the signer must own the DID, the address must match the service entry, and a revoked DID is refused. Rewrite. |
| `@FOG_V1_MEM08` | Gateways are Active DIDs' `FogSilo9P` endpoints; the URI carries the generation. Keep, with the DID service lookup. |
| `@FOG_V1_MEM09` | A control restart no longer empties the table; a new chain is a new table. Rewrite as chain identity/restart. |
| `@FOG_V1_MEM10` | Malformed DID/membership records and unmapped enums still fail closed; add DID and service-endpoint defects. Keep, extended. |
| `@FOG_V1_MEM11` | Every public field still round-trips; add DID, address, epoch, revision and suspects. Keep, extended. |
| `@FOG_V1_AAN*`, `@FOG_V1_TX*` | Unaffected by the membership store; AAN and the record core keep their own contracts. The store's transport is the did9pfs 9P tree, not a new AAN profile. |

The feature file `Membership.feature` is not edited here; its step bindings must be rewritten
with this mapping when the membership slice lands.

## Open decisions for the owner

1. **Global table version.** Confirm the app-maintained `membership_version` (faithful to
   Orleans's `current + 1`) rather than literally using `(epoch, revision)` as the table
   version. The latter cannot express a global version across rows.
2. **IAmAlive.** Confirm off-chain with a 30 s on-chain checkpoint, or specify the exact
   on-chain cadence and accepted chain growth.
3. **Admin DID.** Which identity signs `member_cleanup` and `member_delete_all`? A dedicated
   `did:9mint:fog-admin`, or any Active silo? `DeleteMembershipTableEntries` must be disabled in
   ordinary runs either way.
4. **Silo service type.** Keep the generic dual-homed service and add a silo-specific rule, or
   add a `FogSilo9P` type with exactly one `tcp://` Yggdrasil endpoint and no HTTPS half?
5. **Fourth validator.** Pop-os or rentonsoftworks, and which ports; it must be a non-silo
   process so the three silos remain the subject of the test.
6. **Keyfs records.** The keyfs path and record shape are named here but not designed; they
   deserve their own short amendment before the app holds keyfs.
