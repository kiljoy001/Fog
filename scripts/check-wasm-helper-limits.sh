#!/usr/bin/env bash
# Gate-only rlimit/watchdog smoke check. The helper test runs under a CPU and file-size rlimit;
# the kernel-side watchdog is exercised by the spinning-guest scenario's five-second bound.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
(ulimit -t "${WASM_HELPER_CPU_SECONDS:-30}"; ulimit -f "${WASM_HELPER_FILE_BLOCKS:-65536}"; ulimit -c 0; \
  timeout "${WASM_HELPER_WALL_SECONDS:-30}s" dotnet test \
    "$ROOT/NinePSharp.Fog.Wasm.Tests/NinePSharp.Fog.Wasm.Tests.csproj" \
    -c Release --no-build -v minimal \
    --filter "FullyQualifiedName~AWASMApplicationRunsInOneOSHelperProcessOverPrivate9PFeature")
