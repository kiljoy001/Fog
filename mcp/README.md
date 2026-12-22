# `/bin/mcp` (Limbo)

A Model Context Protocol (MCP) server written in **Limbo** for Inferno / `disvm-sharp` / Fog, supporting:

- **MCP `2026-07-28`** (stateless `server/discover`, per-request `_meta["io.modelcontextprotocol/protocolVersion"]`, `-32022` `UnsupportedProtocolVersionError`)
- **MCP `2025-11-25`** (legacy `initialize` / `notifications/initialized` fallback)

## Concurrency & Safety Architecture

- **Single `reader` proc** (`fd 0`) with a 1 MiB bounded frame limit.
- **Single `writer` proc** (`fd 1`) owning stdout exclusively over a typed `chan of string`.
- **Per-request isolated workers**: `tools/call` and `resources/read` spawn a dedicated proc that immediately calls `sys->pctl(Sys->FORKNS | Sys->NEWPGRP, nil)` to isolate its namespace and process group, and listens on a per-request `cancel` channel via `alt` for `notifications/cancelled`.
- **Zero external JSON dependencies**: Self-contained JSON-RPC 2.0 parser/serializer.

## Tools

| Tool | Purpose |
|---|---|
| `fog_ns_mount` | Mount another application's 9P namespace (`/srv/...`, `net!host!port`, or local `bind`) into `/n/...` or `/work/...` |
| `fog_rc` | Run an `rc` script inside an isolated namespace (`FORKNS`), optionally forking a `gefs` CoW scratchpad |
| `fog_ns_check` | Confined path normalization matching `FogSecurity.dfy`'s `ResolveConfined` |
| `fog_gefs_snap` | Fork, commit, or delete a `gefs` CoW snapshot via `/srv/gefs.ctl` |

Pass `session_id` to `fog_ns_mount` and `fog_rc` to share a persistent, isolated `FORKNS` session actor across multiple tool calls.

## Build

Inside Inferno or with the `limbo` compiler:

```sh
limbo -gw mcp.b
```

Place `mcp.dis` in `/bin/mcp.dis` (or `/bin/mcp`).
