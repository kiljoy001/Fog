# Orleans membership on Fog's fogmember-v1 table

Fog's silos cluster on one `fogmember-v1` table: the pinned Orleans 10.3.1
`IMembershipTable` and `IGatewayListProvider`, with the table's eight operations run where it
is kept. An `IFogMembershipExecutor` runs them:

- `FogMembershipFileExecutor` keeps the table as files on the cluster's data node: the one
  gefs, set up by hand, that holds all cluster data (served with `gefs -a`, attaches
  authenticated by the data node's factotum). There is no election and no consensus; moving
  the data node is a manual step.
- `FogMembershipControlExecutor` sends each operation to a control host as one bounded 9P
  transaction through `FogTransactionClient`, as the first slice did.

`FogMembershipLedger` applies an operation as both keep it: an insert or update succeeds only
against the current table version and etag (and an update only against its row's etag), each
success gives the table a new version and etag, an alive time only moves forward, and cleanup
drops only dead rows whose last sign of life is older than the cut. Only a real conflict
returns false; transport and protocol failures throw.

## The table on the data node

`FogMembershipStore` writes the whole table, as the same LibTab records the control protocol
carries, to `member.0` and `member.1` in turn, each sealed by a SHA-256 of its bytes. A load
takes the sealed slot written last, so a save torn by a crash leaves the save before it. The
table names its service and cluster, and a silo of another finds no table of its own there.

Each operation holds `member.lock`, an exclusive file (`chmod +l`), from before it reads the
table until after it saves it. gefs opens an exclusive file once at a time, so no other silo
reads or writes between an operation's version check and its save: the lock is what makes
the table version a compare-and-swap across silos. A busy lock is tried again until the
operation's deadline. The lock is held while the session keeps the file open, so a silo that
dies or loses its connection lets it go when gefs clunks its fids.

The data node's operator sets the table up once, in a directory of the data node's tree, as
the silos' user, readable and writable by that user alone:

```
mkdir /cluster
touch /cluster/member.0 /cluster/member.1 /cluster/member.lock
chmod 600 /cluster/member.0 /cluster/member.1 /cluster/member.lock
chmod +l /cluster/member.lock
```

A silo creates nothing there: a slot or lock that is not there is an error, and empty slots
hold no table until the first silo's `InitializeMembershipTable(true)` makes one.
`FogMembershipNinePSlots` reaches the directory over 9P on a connection the caller makes;
`FogMembershipDirectorySlots` keeps it in a directory of the host, with the host's file lock.

## Silos and clients

`UseFogClustering` on an `ISiloBuilder` or `IClientBuilder` sets the cluster's service and
cluster ids, the membership table and, for a client, the gateway list (the admitted `Active`
rows with a gateway port). Admission is injected: `FogConfiguredAdmissionList` is the list a
hand-set-up cluster uses, the silo endpoints its operator admits, each bound to its node and
node boot, whatever the silo's generation.

```csharp
var options = new FogMembershipOptions("fog", "cluster", TimeSpan.FromSeconds(30));
var admissions = new FogConfiguredAdmissionList([new(new IPEndPoint(address, 11111), "edwards", boot)]);
silo.UseFogClustering(options, admissions, _ => new FogMembershipFileExecutor(
    new FogMembershipNinePSlots(ConnectToDataNodeAsync, "fog", "main", ["cluster"]), options));
```

The silos talk to each other on Orleans' own tcp transport. Carrying that over Fog's own
transport (`/transport/orleans` in the cluster proposal) is not done.

The tests run the table on both executors, the file table on a host directory and on Fog's
gefs served on loopback tcp, and real silos and a client clustering through it.
