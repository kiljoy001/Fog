# Namespace verification

## Fog shared-root namespace export — 2026-10-01

`NinePSharp.Fog.Namespaces` serves each enrolled node its own namespace over 9P. A host's
`FogSharedRoot` is a durable root directory grain (`/`, `/mnt`, `/bin`, `/n`, unwritable
placeholders per namespace(4)) plus a process-group grain; applications are grains mounted at
`/mnt/{app}`. `FogNamespaceAttachResolver` takes the principal only from the node certificate
(`FogNodePolicy`), copies the shared group for each attach and gives the session the node's
`AuthorizedResourceOperations` view. `SharedRootAncestry` extends containment across the shared
root's operator mounts only, so a node's own binds never widen its grants. `BoundedNamespaceExport`
applies the control export's session, fid, request, message-size and lifetime bounds.
`DistributedNamespaceAttach.Resources`, `DistributedNamespaceOperations.WithResources` and
`IAncestryResourceGrain` were added to the Orleans layer; `FogNodeListener` accepts any dispatcher.

- Features: `docs/specifications/fog-foundation/NamespaceViews.feature` (design) and the
  executable `NinePSharp.Fog.Namespaces.Tests/Features/NamespaceViews.feature`, run against a
  two-silo Orleans test cluster with real certificates and, for FOG_VIEW_011, the TLS listener.
- Tests: 38 passed in `NinePSharp.Fog.Namespaces.Tests`; Orleans 148, Fog server 151,
  authorization 96 and namespace 478 unchanged and passing.
- Coverage: 100% lines and methods, 99.5% branches (the remainder is a `lock` statement's
  compiler-generated branch).
- Stryker: `stryker-config-fog-namespaces.json` 100% (196 killed, 0 timeouts, 0 survivors);
  Orleans 100% (118) and Orleans server 100% (172) after the changes. No exclusions. The first run
  found 62% and an off-by-one hazard: had path numbers been allocated downward, the first entry
  after the root would get number 0, the "no parent" sentinel.
- `bash scripts/run-quality.sh`: passed; merged coverage 86.06% lines, 77.77% branches.

`srv(1)` now dials a machine's 9P service, posts the connection in `/srv`, and, with `-m` or a
mount flag, mounts it; `/bin/9fs` is the `srv -m` form for a host (`NinePSharp.Fog.Commands/SrvCommand.cs`,
with a loopback test in `NinePSharp.Fog.Rc.Tests/SrvTests.cs`).  The test suite also mounts a real
9front VM's `exportfs -r` over TCP when `FOG_SRV_9FRONT` names the forwarded address
(`tcp!127.0.0.1!15564` in the VM harness), reads and creates through the mounted tree, and runs
concurrent mounts and creates.  `NinePSharp.Fog.Coyote.Tests/SrvInterleavingTests.cs` explores
concurrent `srv` mounts under Coyote with data-race checking.  This is 9front's mechanism for
mounting a raw 9P server.

`rimport(1)` (`NinePSharp.Fog.Commands/Rimport.cs`) follows 9front's `rimport`: it dials rcpu,
authenticates through factotum, negotiates TLS-PSK, sends `exec exportfs -r <tree>`, and mounts the
resulting conversation.  Fog has no devtls, so `Process.MountStreamAsync` mounts the C# TLS stream
through `StreamPeer`/`StreamLease`, and a holder process keeps the conversation's descriptor open
after `rimport` exits.  The test mounts `dev9p.rentonsoftworks.coin:/lib/ndb` and reads `common`
when `FOG_RIMPORT_PASS` is set, and mounts the posted `/srv` file a second time.  `-s` posts the
stream descriptor as 9front's rimport posts fd 0.  `-p` (aan) is the one flag not implemented, as
Fog has no aan.

Not yet done: `/n/{name}` resolution on walk, `rimport -p`, installation by writing `/bin/{app}`, each
application's own namespace, and resource-side (grain) authorization checks.
