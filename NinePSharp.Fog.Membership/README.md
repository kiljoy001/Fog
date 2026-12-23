# Orleans membership over the shared fogmember-v1 table

This library is the first membership slice from
[MembershipDid.md](../../docs/specifications/fog-v1-profiles/MembershipDid.md): the pinned
Orleans 10.3.1 `IMembershipTable` and `IGatewayListProvider` mapped onto the control host's
bounded `fogmember-v1` transactions.

The chain is not read here yet. An injected `IAdmissionList` supplies the address-to-DID
index and the admitted DID set; the production chain reader and the control-host service
are later slices. Status, generation, suspect votes and `IAmAlive` live in the shared
table, never on the chain. No native Orleans silo or gateway listener is opened.

The record codecs live in `NinePSharp.Fog` (`fogmemberop-v1`, `fogmember-v1`,
`fogmembervotes-v1`, `fogmemberreply-v1`). The adapter uses the existing
`FogTransactionClient`; only a real CAS conflict returns false, while transport and
protocol failures throw.
