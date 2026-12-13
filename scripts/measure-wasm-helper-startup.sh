#!/usr/bin/env bash
# Gate-only startup measurement for one helper per guest. Each run starts the helper through the
# WasmHelper feature and times the whole dotnet test invocation; the report is the wall time of N
# runs, not a substitute for the helper's phase timestamps.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RUNS="${RUNS:-5}"
OUT="${OUT:-$ROOT/.artifacts/wasm-helper-startup.txt}"
: > "$OUT"
for i in $(seq 1 "$RUNS"); do
  start=$(date +%s%N)
  dotnet test "$ROOT/NinePSharp.Fog.Wasm.Tests/NinePSharp.Fog.Wasm.Tests.csproj" \
    -c Release --no-build -v quiet \
    --filter "FullyQualifiedName~AWASMApplicationRunsInOneOSHelperProcessOverPrivate9PFeature" \
    >/dev/null
  end=$(date +%s%N)
  echo $(( (end - start) / 1000000 )) >> "$OUT"
done
sort -n "$OUT" | awk 'NR==1{min=$1} {a[NR]=$1} END{printf "runs=%d min=%dms max=%dms p50=%dms\n", NR, min, a[NR], a[int((NR+1)/2)]}'
