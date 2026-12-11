# Orleans membership over the 9mint chain, anchored by silo DIDs

Status: proposed amendment, revised to the owner's corrections of 2026-12-10. It
**supersedes in part** [Membership.md](Membership.md): the single control host, its
ephemeral boot-bound table and the LibTab `fogmemberop-v1` encoding are replaced by the
admission-list design below. The eight `IMembershipTable` methods, the
`IGatewayListProvider` contract, the pinned Orleans 10.3.1 field mapping, the enum and time
rules, and the distinction between "conflict" and "provider unavailable" remain the adapter's
contract; this document maps them onto the chain and the control host's shared 9P table.

No code in this change. The 9mint, secstorechain, did9pfs and didctl behaviour cited here was
read from the owner's repositories and is not modified:
[9mint](https://github.com/kiljoy001/9mint) (Tendermint Core v0.34.24 fork, native Plan 9) and
[secstorechain](https://github.com/kiljoy001/secstorechain) (ABCI app, `app/did.go`,
`app/tx.go`, `app/hybrid_pq.go`, `cmd/did9pfs`, `cmd/didctl`, `cmd/didgateway`).

## The design in one paragraph

The chain records **only who may be in the cluster**: the cluster owner's DID document carries
a `verifiableCredential` array, each entry an owner-signed credential whose subject is a silo
DID and whose address is that silo's `FogSilo9P` endpoint. A silo is admitted or removed by a
rare, deliberate `did_put` of the owner document. Everything else about membership is
**off-chain in one shared table**: the existing `Membership.md` design, an ephemeral
`fogmember-v1` table served over 9P by the control host and read and written by every silo.
Joining/Active/Dead status, generation, suspect votes and `IAmAlive` live there and are decided
by Orleans's own silo-to-silo probing and voting. The chain never sees them. Insertion into the
table is gated by the chain admission check: an unadmitted DID cannot insert a row. A joining
silo reads the owner document and is refused unless its DID has a valid owner-signed credential.
The `verifiableCredential` field is enabled by the DID-extension configuration, not hardcoded in
the struct.

## Identity: `FogSilo9P` and `FogClusterOwner`

Each silo has one `did:9mint:<silo>` identity, for example `did:9mint:pop-os`,
`did:9mint:edward`, `did:9mint:renton`. The identifier accepts the app's existing `validIdent`
grammar (letters, digits, `.`, `_`, `-`, `@`; at most 64 bytes), so the host names are valid.

The DID document is the app's fixed core plus the configured extension members (next section).
Roles and addresses go in `service`, which the core keeps:

```json
{
  "id": "#fog-silo",
  "type": "FogSilo9P",
  "serviceEndpoint": [
    "https://scottjguyton.dev/did/9mint/pop-os",
    "tcp://[200:9caf:5f08:1800:dafd:3924:b47:4a7f]:11111"
  ]
}
```

```json
{
  "id": "#fog-owner",
  "type": "FogClusterOwner",
  "serviceEndpoint": [
    "https://scottjguyton.dev/did/9mint/fog-owner",
    "tcp://[200:9caf:5f08:1800:dafd:3924:b47:4a7f]:11111"
  ]
}
```

- `FogSilo9P` is the silo's identity and address. The second endpoint is the 9P endpoint: the
  Yggdrasil address and port 11111 (the port the probes found open on all three hosts). The
  first endpoint is the didgateway URL for that DID, already the `didctl` default
  (`https://scottjguyton.dev/did/9mint/<id>`; `cmd/didctl/main.go:169,195`). The gateway serves
  `GET /did/9mint/<id>`. The app's `validateDualHomedService` requires at least one
  non-Yggdrasil `https` endpoint and one `200::/7` address; this shape satisfies it. Fog dials
  **only** the Yggdrasil endpoint; the didgateway URL is the required HTTPS half.
- `FogClusterOwner` is a role marker. A DID whose document holds this service entry is the
  cluster owner; it issues the admission credentials. Its Yggdrasil half can be the owner's
  own control endpoint and is not used for membership traffic.
- **Keys.** The DID document carries one `HybridEd25519MLDSA65_2026` verification method: the
  Ed25519 and ML-DSA-65 public keys. The silo's DID key is separate from the 9mint validator
  key. A Fog silo is **not** a validator, so the validator key belongs to the existing 9mint
  node and is not part of a Fog silo's identity.

## The extension field: enabled by configuration

Membership uses a `verifiableCredential` array in the cluster owner's DID document. It is **not**
a new field added to `DIDDocument` in code. The app keeps its fixed core fields plus an
extensions map of extra top-level JSON members, and a configuration file (`did-extensions.json`)
lists the allowed extra fields. `verifiableCredential` is one of them, with an array kind and the
built-in `credentials` validator. Adding a field is configuration; only a new validator kind
needs code.

- Unknown top-level fields not in the configuration are **rejected**, not silently dropped.
  Today `json.Unmarshal` into the fixed model drops them (`app/did.go:54`, `getDID` at
  `app/did.go:212`); that behaviour hid this exact problem, so the extension mechanism replaces
  it.
- The `credentials` validator enforces the rules below: issuer has `FogClusterOwner`, proof
  verifies against the issuer's current hybrid key, subject DID exists and is not revoked, and
  the subject's `FogSilo9P` endpoint matches the credential's address. The array is bounded by
  the configured count/byte limits.
- Consensus: every one of the six validators must run the same configuration, or their app
  hashes diverge. The configuration carries an activation height and its SHA-256 is reported in
  ABCI `Info` and folded into state, so a mismatched validator is detectable. The rollout on
  `euro-9mint-1` is specified in the secstorechain DID-extension document, not here, and is not
  part of this task.
- There is **no new transaction type**. Admission and removal are the existing `did_put` on the
  owner document; `did_rotate`/`did_revoke` remain the key-lifecycle operations. The app's
  `checkDIDTx` already requires a `did_put` to be signed by the document's current hybrid key
  and to carry a strictly greater `(epoch, revision)`.

## The admission credential

A credential is a W3C-style signed statement that one silo DID may be in the cluster:

```json
{
  "@context": ["https://www.w3.org/2018/credentials/v1"],
  "id": "urn:uuid:8f2f1d9e-4f1a-4b2e-9c3d-5a6b7c8d9e0f",
  "type": ["VerifiableCredential", "FogSiloMembershipCredential"],
  "issuer": "did:9mint:fog-owner",
  "issuanceDate": "2026-12-10T00:00:00Z",
  "credentialSubject": {
    "id": "did:9mint:pop-os",
    "address": "tcp://[200:9caf:5f08:1800:dafd:3924:b47:4a7f]:11111"
  },
  "proof": {
    "type": "HybridEd25519MLDSA65_2026",
    "created": "2026-12-10T00:00:00Z",
    "proofPurpose": "assertionMethod",
    "verificationMethod": "did:9mint:fog-owner#key-1",
    "proofValue": "<ed25519 signature hex>",
    "proofValueMlDsa65": "<ml-dsa-65 signature hex>"
  }
}
```

- `credentialSubject.id` is the admitted silo DID; `address` is its `tcp://` `FogSilo9P`
  endpoint.
- `proof` is the owner's hybrid signature over the canonical credential bytes without the
  `proof` member.
- The credential carries **only** the admission: the DID and its address. Status, generation,
  proxy port, names, zones, ticks, suspect votes and alive time are not in it and never go on
  the chain.

`DIDDocument.Validate` through the configured `credentials` validator must enforce, for every
credential:

1. the issuer is a DID whose **current** document has a `FogClusterOwner` service entry;
2. the proof verifies against that issuer DID's current hybrid key;
3. the subject DID exists and is not revoked;
4. the subject's `FogSilo9P` endpoint equals the credential's `address`;
5. the array is within its configured count/byte limits.

## The chain is the admission list; the shared 9P table is the membership table

- **On-chain:** the owner document's `verifiableCredential` array, and its `(epoch, revision)`.
  Written only when the owner admits or removes a silo. This is a rare, deliberate owner
  action; a silo cannot admit itself.
- **Off-chain:** the control host's ephemeral `fogmember-v1` table over 9P, exactly the
  [Membership.md](Membership.md) design. Every silo reads and writes it through the control
  host's 9P endpoint. It holds the rows: `status` (`None`, `Created`, `Joining`, `Active`,
  `ShuttingDown`, `Stopping`, `Dead`), `generation`, `proxy_port`, host/silo names, zones,
  `start_ticks`, `status_ticks`, suspect votes and `IAmAlive`.
- **The admission gate.** The table is not a free-for-all: a row insert is accepted only after
  the adapter has checked the chain admission for that DID. An unadmitted DID's insert is
  refused; a removed DID's row is dropped and cannot be re-inserted.
- A silo that does not respond to probes is `Dead`. A surviving silo writes that status to the
  shared table as a normal `fogmember` update, authenticated by the control host's node policy.
  It needs no DID signature, and it never touches the chain.
- **The control host's availability is the remaining liveness dependency.** Orleans already
  tolerates the table being briefly unavailable; a long outage stalls joins, status changes,
  suspect votes and death records, even though probes still run. The chain admission list does
  not remove this single point of failure; the architecture's replicated store remains the
  direction. The owner signing agent is needed only to admit or remove a silo.

## Joining: the admission check

A silo starting up or rejoining reads the owner DID document through did9pfs:

1. find a credential whose `credentialSubject.id` is its own DID;
2. verify the issuer has `FogClusterOwner` and the proof against the issuer's current hybrid key;
3. verify its own DID exists, is not revoked, and its `FogSilo9P` endpoint equals the
   credential's address.

If any step fails, the silo is refused: it does not insert a row into the shared table, does not
become a gateway, and reports the admission failure. If it passes, it inserts its row into the
shared table (status `Joining`, then `Active`) and the off-chain membership protocol takes over.
A removed DID's credential is no longer in the owner document, so its next join check fails; its
shared-table row is also dropped by the survivors.

## Mapping the eight methods and the gateway provider

| Orleans method | Mapping | Fit |
| --- | --- | --- |
| `InitializeMembershipTable(bool tryInit)` | Read the owner DID document, verify `FogClusterOwner` and the credential array, and load the admission set; connect to the control host's shared `fogmember-v1` table over 9P. `tryInit` never creates a DID, a chain or a row. | **Partial.** The chain supplies admissions; the row table is the control host's 9P table. |
| `ReadRow(SiloAddress)` | Resolve the address to a DID, confirm the DID is admitted, then read its row from the shared table. A DID that is admitted but has not joined has no row (zero entries); an unadmitted DID is absent. | Fits, with the reverse index and the admission filter. |
| `ReadAll()` | Read the shared table's rows for admitted DIDs at one `fogmember` snapshot; the table version/etag is the existing `fogmember` table's. | Fits. |
| `InsertRow(entry, TableVersion)` | A silo joins: check its DID's admission credential first; if absent/invalid, refuse. If admitted, insert the row into the shared table through the control host and advance the table version. **No chain write.** | Fits, gated by the chain admission. |
| `UpdateRow(entry, etag, TableVersion)` | Update the row in the shared table (status, generation, suspects) with the `fogmember` CAS; no chain write. | Fits. |
| `UpdateIAmAlive(entry)` | The shared table's `alive` update (existing `Membership.md`), which does not change the table version; no chain write. | **Off-chain by decision.** |
| `CleanupDefunctSiloEntries(beforeDate)` | Remove `Dead` rows from the shared table before the cutoff; no chain write. | Fits. |
| `DeleteMembershipTableEntries(clusterId)` | Clear the shared table's rows; it does **not** remove admissions. Removing an admission is a separate owner `did_put` of the credential array. | **Table-only.** |
| `IGatewayListProvider.GetGateways()` | Return `gwy.tcp://[<ygg>]:11111/<generation>` for the shared table's `Active` rows of admitted DIDs with a published `FogSilo9P` endpoint. The custom connection factory resolves it to the 9P/AAN endpoint; no native gateway listener. | Fits. A failed refresh is unavailable, not an empty list. |

The adapter never opens a native Orleans silo or gateway socket and never opens a database
connection. The only listening endpoint a Fog silo owns is its 9P endpoint; did9pfs and the
existing 9mint node are separate processes with their own ports.

## Where the mapping does not fit

1. **Orleans knows a `SiloAddress`, not a DID.** `ReadRow` and the suspect/update paths take
   `(IP, port, generation)`. The adapter keeps a reverse index `([ygg], port, generation) ->
   DID` built from the admitted credentials and the shared rows. Two DIDs publishing the same
   address is a configuration error. An address change is an owner credential update, not an
   in-place edit by the silo.
2. **Two stores, two authorities.** The chain is the durable admission list; the control
   host's `fogmember-v1` table is the shared, ephemeral row table. `InsertRow` is a shared-table
   insert gated by the chain admission, and a removed DID's row is dropped. `TableVersion`/
   `TableEtag` are the existing `fogmember` table's; the admission is checked on insert and
   join, not folded into the row version.
3. **Admission is owner-only and rare.** A silo cannot add itself. The owner signing agent
   (`fog-owner-agent`, factotum-style holder of the owner key) is needed for admit/remove only;
   it is not needed for liveness, death detection or normal status changes.
4. **The control host is the remaining single point of failure.** The shared table lives on it;
   Orleans tolerates brief unavailability, but a long outage stalls joins, status changes,
   suspect votes and death records. The chain admission does not fix this; the architecture's
   replicated store is the eventual answer. The control host is not a validator.
5. **`DeleteMembershipTableEntries` is table-only.** It clears rows, not admissions. The
   destructive "remove everyone" operation is an owner `did_put` replacing the credential array,
   and it is a separate decision.
6. **Admission is not validator membership.** A Fog silo is not a validator. Removing its
   credential removes it from the cluster's admitted set; the six 9mint validators are
   untouched.
7. **An admitted DID is not yet a row.** Between admission and the first join, `ReadRow`
   returns zero entries; the shared row appears only when the silo inserts it. The admission
   list is the set of candidates, not the set of running members.
8. **Version width.** The shared table's version is the `fogmember` int32 version from
   `Membership.md`; the owner document's `epoch`/`revision` are `uint32` in `app/did.go` and
   are not the row version. The adapter fails closed at `2147483647`.

## Fault tolerance, stated honestly

The chain is the existing live `euro-9mint-1` cluster: **six validators**. With 6 validators,
more than two-thirds is 5, so the chain tolerates **one** validator failure. The Fog silos are
**not** validators; the three-host test does not add a fourth validator and does not change the
chain's six. A Fog silo's death does not reduce the chain's quorum; it is an off-chain Orleans
decision and needs no chain write.

What that means for the test:

- Killing edward's Fog silo leaves the chain's six validators intact. The survivors write it
  `Dead` in the control host's shared table from their own probes; no credential changes.
- If the chain itself loses more than one validator, admission changes stop even though the
  Fog silos are alive. Normal membership (status, probes) continues through the shared table.
- If the control host is down, the shared table is unavailable. Orleans tolerates brief
  unavailability; a long outage stalls joins, status changes and death records. This is the
  remaining liveness dependency and the known single point of failure.
- If `fog-owner-agent` is down, admissions and removals stall; liveness and death detection do
  not.
- No Fog test stops a live chain validator.

## Rotation, revocation and admission

- **Silo `did_rotate`.** The silo's key changes; the owner replaces its admission credential
  (same subject, new proof/address) or removes it. The old credential is no longer valid.
- **Silo `did_revoke`.** The document is permanently revoked; the owner removes the credential.
  The DID can never be admitted again; a new key means a new DID.
- **Owner `did_rotate`.** Rotating the owner key re-signs the owner document and every
  credential proof; the agent re-issues the array. This is a planned re-issuance.
- **Removal.** The owner `did_put` removes the credential. The control host drops the shared
  row on the next admission refresh; the removed silo's join check fails.
- **Consensus.** None of these changes the 9mint validator set.

## Alternative (not chosen)

Each silo's own DID document could carry its owner-signed admission credential. That would
spread the admission set across the silos' documents; the join check would have to find the
right document and the owner would have to update each one. The owner document is kept as the
single admission list with one version and one place to add or remove.

## Tests on the live chain

The owner has approved test writes to the live chain, so there is no private chain, no new
genesis and no Fog validator.

- **Identity isolation.** Tests use a dedicated test `cluster_id` (for example
  `fog-cluster-test`), a test owner DID, and test silo DIDs. They never write to the chain's
  production owner or secstore records.
- **Endpoint.** Run one did9pfs on pop-os against the live RPC (`127.0.0.1:26657`), exposed on
  the Yggdrasil address at port 5649 (open and reachable on all three hosts); the silos read the
  owner document there. did9pfs is unauthenticated, so the test endpoint is restricted to the
  three Yggdrasil peers; the chain still validates every signed transaction.
- **Shared table.** Run the control host's `fogmember-v1` 9P service (the existing
  `Membership.md` design) for the test cluster. It is ephemeral; a control restart empties it,
  while the chain admissions persist.
- **Writes.** Admission/removal is a `did_put` by a test `fog-owner-agent`. Status, generation,
  suspect votes and death are written to the control host's shared table, never to the chain.
- **Teardown.** Replace the test owner document with an empty `verifiableCredential` array (or
  revoke the test DIDs), and discard the test control host's table state. The chain, its
  genesis, its validator keys and its production records are never deleted.
- **Evidence.** The acceptance report records the live chain id, height and app hash, the test
  `cluster_id`, the owner document `(epoch, revision)` at each admission write, and the shared
  table's version/etag and rows separately.

## Scenario impact

| Scenario | Change |
| --- | --- |
| `@FOG_V1_MEM01` | Initialization loads the admission set from the owner DID document and connects to the control host's shared `fogmember-v1` table. The table version/etag is the `fogmember` table's. Rewrite. |
| `@FOG_V1_MEM02` | The insert race is on the shared table, gated by admission; the table's CAS decides. The chain admission is not a per-row write. Rewrite. |
| `@FOG_V1_MEM03` | Shared-table row CAS, plus the credential issuer/proof/subject rules for the admission. Rewrite. |
| `@FOG_V1_MEM04` | ReadRow/ReadAll are one shared-table snapshot filtered by admission; still coherent. Keep, with the `fogmember` envelope. |
| `@FOG_V1_MEM05` | There is no on-chain `IAmAlive`; the scenario asserts a shared-table alive update and a probe-driven `Dead`. Rewrite. |
| `@FOG_V1_MEM06` | Cleanup is a shared-table operation; no chain write. Rewrite the store. |
| `@FOG_V1_MEM07` | Admission authorization is the credential: issuer has `FogClusterOwner`, proof verifies, subject exists/not revoked, address matches; table writes carry the control host's node identity. Rewrite. |
| `@FOG_V1_MEM08` | Gateways are shared-table Active rows of admitted DIDs; the URI carries the generation. Keep, with the admission filter. |
| `@FOG_V1_MEM09` | A control restart empties the ephemeral shared table, while the chain admissions persist; each silo re-inserts after its admission check. Rewrite. |
| `@FOG_V1_MEM10` | Malformed owner documents, credentials and proofs fail closed; add credential/issuer/subject defects. Keep, extended. |
| `@FOG_V1_MEM11` | The admission credential round-trips its subject/address; the row fields stay in the shared table. Rewrite. |
| `@FOG_V1_AAN*`, `@FOG_V1_TX*` | Unaffected by the membership store; AAN and the record core keep their own contracts. |

The feature file `Membership.feature` is not edited here; its step bindings must be rewritten
with this mapping when the membership slice lands.

## Remaining implementation detail

The exact JSON field names for the `verifiableCredential` array and the credential/proof, the
canonical bytes the proof signs, and the exact `did-extensions.json` schema are still to be
fixed by the secstorechain DID-extension work. Everything else above is decided.

## Implementation plan: first slice

Status: after `274d3ac`; the configurable DID extension is merged in secstorechain
(`hybrid-pq-did`, merge `2a34590`). This plan covers the first slice only: the
eight-method adapter against an in-memory 9P control-host fake and a fake admission
list. No chain, no Orleans silo, no real host.

| Piece | Project |
| --- | --- |
| `IMembershipTable` and `IGatewayListProvider` adapter, the admission interface, the address-to-DID index | `NinePSharp.Fog.Membership` (new) |
| `fogmemberop-v1`/`fogmemberreply-v1`/`fogmember-v1`/`fogmembervotes-v1` record codecs and bounds | `NinePSharp.Fog` (reuse) |
| 9P transaction submission and snapshot reads | `NinePSharp.Fog.Server` (`FogTransactionClient`) and `NinePSharp.Client` (reuse) |
| Production `fogmember-v1` control-host service | `NinePSharp.Fog.Server` (later, not this slice) |
| Shared-root grains and the silo host | `NinePSharp.Fog.Namespaces` and the proposed `NinePSharp.Fog.Silo` (later) |
| Fuzz target | `NinePSharp.Fog.Fuzzer` (reuse) |
| Unit/property/BDD tests, the in-memory control host, the fake admission list | `NinePSharp.Fog.Membership.Tests` (new) |

**First slice.** `FogMembershipTable` maps the eight methods to the existing
`fogmember-v1` transaction tree; `FogGatewayListProvider` maps Active admitted rows
to `gwy.tcp://...`. An injected `IAdmissionList` gates `InsertRow` and filters reads;
the fake admission is an in-memory set. The test control host is an in-process
`FogTransactionFileTree` with an in-memory `fogmember-v1` service, served by
`FogUserListener` on `127.0.0.1:0` (real 9P, no real host); the adapter uses the
existing `FogTransactionClient`. `TableVersion`/etag/CAS are the table's;
`DeleteMembershipTableEntries` clears rows only; `UpdateIAmAlive` does not change
the version. The later slices are the production control-host service, the
did9pfs/chain admission reader and `fog-owner-agent`, the silo host, and AAN /
`/transport/orleans`; none are in this slice.

**Tests (red first, then green, Stryker on the new files).**

- Unit/BDD: the eight methods; the admission gate (unadmitted read and insert
  refused); admitted-but-no-row absence; address-to-DID; CAS conflicts; table
  version and etag; status/enum/time/zone/name round-trip; suspect votes; cleanup
  cutoff; table-only delete-all; gateway filtering.
- FsCheck: version monotonic and never reused; CAS; row and vote round-trip;
  admission invariant; gateway only Active and admitted.
- Fuzz: the `fogmemberop-v1`/`fogmemberreply-v1`/`fogmember-v1`/`fogmembervotes-v1`
  parser, bounds, enums and times.
- Stryker: `stryker-config-fog-membership.json` scoped to the new adapter and record
  files; zero surviving mutants in the admission, CAS and gateway paths.
