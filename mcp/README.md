# `/bin/mcp` (Limbo)

A Model Context Protocol (MCP) server written in **Limbo** for Inferno / `disvm-sharp` / Fog, supporting:

- **MCP `2026-07-28`** (stateless `server/discover`, per-request `_meta["io.modelcontextprotocol/protocolVersion"]`, `-32022` `UnsupportedProtocolVersionError`)
- **MCP `2025-11-25`** (legacy `initialize` / `notifications/initialized` fallback)

## Concurrency & Safety Architecture

- **Single `reader` proc** (`fd 0`) holding at most 1 MiB of a frame: the rest of an oversized frame is read and dropped, and it is answered with one `-32600` "frame too large".
- **Single `writer` proc** (`fd 1`) owning stdout exclusively over a typed `chan of string`.
- **A dispatcher that never waits on a worker**: cancel channels hold one cancel, so sending one never blocks; a session actor's queue is bounded (8) and a full one is refused. At EOF every request in flight is cancelled and waited for before the server exits.
- **Per-request isolated workers**: `tools/call` and `resources/read` spawn a dedicated proc that immediately calls `sys->pctl(Sys->FORKNS | Sys->NEWPGRP, nil)`; each tool runs in a process group of its own, killed with every group made under it (`killtree`) when `notifications/cancelled` names its `requestId`, so a tool that takes a new process group does not outlive its cancel.
- **Bounds**: 32 requests in flight, 16 sessions, JSON nesting 64, 64 KiB of rc output; past them a request is refused with `-32603` "busy: …". Request ids are unique among requests in flight and never null (`-32600`).
- **Zero external JSON dependencies**: a strict RFC 8259 parser (numbers, escapes, `\u` with surrogate pairs; no raw control characters) and serializer.

## Tools

| Tool | Purpose |
|---|---|
| `fog_ns_mount` | Mount another application's 9P namespace (`/srv/...`, `net!host!port`, or local `bind`) at an absolute mountpoint under `/n` or `/work`, confined there (`..` clamps at `/n` or `/work`); `mode` is `replace`, `before`, `after` or `create` |
| `fog_rc` | Run an `rc` script (`/bin/rc.dis -c script`) inside an isolated namespace (`FORKNS`), optionally forking a `gefs` CoW scratchpad; stdout and stderr are the result, a `fail:` exception makes it an error, and no `rc.dis` is an error, not a success |
| `fog_ns_check` | Confined path normalization matching `FogSecurity.dfy`'s `ResolveConfined`: `path` is relative to the absolute `root` |
| `fog_gefs_snap` | Fork, commit, or delete a `gefs` CoW snapshot via `/srv/gefs.ctl`; the label and target are 1-64 of `[A-Za-z0-9._-]`, so no argument can add a ctl command |

Names given to the namespace (paths, sources, mountpoints, anames) may hold no control characters.

Pass `session_id` to `fog_ns_mount` and `fog_rc` to share a persistent, isolated `FORKNS` session actor across multiple tool calls; a session's mounts are seen by that session alone.

## Tests

`mcptest.sh` compiles `mcp.b`, runs it under a headless Inferno `emu`, and checks the protocol and security cases above (stalls, cancellation, a tool that leaves its process group to outlive its cancel, EOF, limits, ctl injection, confinement, session isolation, rc, the parser).

The `platform_*` cases run infernode's own adversarial tests of the emu the server runs on, each in an emu of its own under the interpreter and the JIT: `kill_escape_test`, `kill_deadserver_test`, `export_hostile_test`, `export_limits`, `styxservers_hostile_test`, `handshake_fuzz_test`, `authneg_test`, and `tools/sysfuzz` on infernode CI's fixed seeds. Together they take about ten minutes.

```sh
INFERNO=~/Repo/infernode-amd64 sh mcp/mcptest.sh [case ...]
```

## Build

Inside Inferno or with the `limbo` compiler:

```sh
limbo -gw mcp.b
```

Place `mcp.dis` in `/bin/mcp.dis` (or `/bin/mcp`).
