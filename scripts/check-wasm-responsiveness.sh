#!/usr/bin/env bash
# Gate-only responsiveness check: a spinning helper is reaped while the test process stays live.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
timeout "${WASM_REAP_TIMEOUT:-15}s" dotnet test \
  "$ROOT/NinePSharp.Fog.Wasm.Tests/NinePSharp.Fog.Wasm.Tests.csproj" \
  -c Release --no-build -v minimal \
  --filter "FullyQualifiedName~ASpinningGuestIsReapedAndItsProcEntryDisappears"
