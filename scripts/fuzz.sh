#!/usr/bin/env bash
# Coverage-guided fuzzing for Fog via SharpFuzz and AFL++.

set -euo pipefail

TARGET="${1:-fog}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$ROOT/NinePSharp.Fog.Fuzzer"
OUT="$ROOT/.artifacts/fuzz/bin/$TARGET"
FUZZ_SECONDS="${FUZZ_SECONDS:-10}"

if ! command -v sharpfuzz >/dev/null 2>&1; then
  echo "ERROR: sharpfuzz is not on PATH" >&2
  exit 1
fi

if ! command -v afl-fuzz >/dev/null 2>&1; then
  echo "ERROR: afl-fuzz is not on PATH" >&2
  exit 1
fi

case "$TARGET" in
  fog)
    CORPUS="$ROOT/corpus/fog"
    INSTRUMENT=("NinePSharp.Fog.dll")
    ;;
  fog-files)
    CORPUS="$ROOT/corpus/fog"
    INSTRUMENT=("NinePSharp.Fog.Server.dll" "NinePSharp.Fog.dll")
    ;;
  fog-dispatcher)
    CORPUS="$ROOT/corpus/fog-dispatcher"
    INSTRUMENT=("NinePSharp.Fog.Server.dll" "NinePSharp.Fog.dll")
    ;;
  fog-wasm)
    CORPUS="$ROOT/corpus/fog-wasm"
    INSTRUMENT=("NinePSharp.Fog.Wasm.dll" "WebAssembly.dll")
    ;;
  fog-wasm-9p)
    CORPUS="$ROOT/corpus/fog-wasm-9p"
    INSTRUMENT=("NinePSharp.Fog.Wasm.dll" "NinePSharp.dll")
    ;;
  fog-dis)
    CORPUS="$ROOT/corpus/fog-dis"
    INSTRUMENT=("NinePSharp.Fog.Dis.dll" "DisVM.dll")
    ;;
  fog-process-state)
    CORPUS="$ROOT/corpus/fog-process-state"
    INSTRUMENT=("NinePSharp.Fog.ProcessGrains.dll")
    ;;
  *)
    echo "usage: FUZZ_SECONDS=30 scripts/fuzz.sh [fog|fog-files|fog-dispatcher|fog-wasm|fog-wasm-9p|fog-dis|fog-process-state]" >&2
    exit 2
    ;;
esac

if [ ! -d "$CORPUS" ] || [ -z "$(find "$CORPUS" -maxdepth 1 -type f -print -quit)" ]; then
  echo "ERROR: no seed corpus files in $CORPUS" >&2
  exit 1
fi

echo "building fuzz target: $TARGET"
rm -rf "$OUT"
dotnet publish "$PROJECT/NinePSharp.Fog.Fuzzer.csproj" -c Release -o "$OUT"

for assembly in "${INSTRUMENT[@]}"; do
  echo "instrumenting $assembly"
  # SharpFuzz.CommandLine 2.2.0 targets .NET 9; let it run on the newer runtime the gate has.
  DOTNET_ROLL_FORWARD=Major sharpfuzz "$OUT/$assembly"
done

RUN_ID="${TARGET}-$(date +%Y%m%d%H%M%S)-$$"
FINDINGS="$ROOT/.artifacts/fuzz/findings/$RUN_ID"
LOG="$ROOT/.artifacts/fuzz/logs/$RUN_ID.log"
DOTNET_BIN="$(command -v dotnet)"
mkdir -p "$(dirname "$FINDINGS")"
mkdir -p "$(dirname "$LOG")"

export AFL_I_DONT_CARE_ABOUT_MISSING_CRASHES="${AFL_I_DONT_CARE_ABOUT_MISSING_CRASHES:-1}"
export AFL_SKIP_BIN_CHECK="${AFL_SKIP_BIN_CHECK:-1}"
export AFL_SKIP_CPUFREQ="${AFL_SKIP_CPUFREQ:-1}"
export AFL_NO_UI="${AFL_NO_UI:-1}"
export AFL_QUIET="${AFL_QUIET:-1}"

echo "starting afl-fuzz for ${FUZZ_SECONDS}s; findings land in $FINDINGS"
set +e
timeout "${FUZZ_SECONDS}s" afl-fuzz -i "$CORPUS" -o "$FINDINGS" -t 5000 -m none \
  -- "$DOTNET_BIN" "$OUT/NinePSharp.Fog.Fuzzer.dll" "$TARGET" >"$LOG" 2>&1
status=$?
set -e

STATS="$FINDINGS/default/fuzzer_stats"
if [ -f "$STATS" ]; then
  stat_value() {
    awk -F: -v key="$1" '{gsub(/ /, "", $1); if ($1 == key) {gsub(/ /, "", $2); print $2; exit}}' "$STATS"
  }
  crashes=$(stat_value saved_crashes)
  hangs=$(stat_value saved_hangs)
  corpus=$(stat_value corpus_count)
  execs=$(stat_value execs_done)
  echo "afl-fuzz stats: corpus=${corpus:-?} execs=${execs:-?} crashes=${crashes:-?} hangs=${hangs:-?}"
  if [[ "${execs:-0}" -eq 0 || "${crashes:-0}" -ne 0 || "${hangs:-0}" -ne 0 ]]; then
    echo "ERROR: fuzz campaign must execute inputs without crashes or hangs" >&2
    exit 1
  fi
else
  tail -n 80 "$LOG" >&2
  echo "ERROR: fuzz campaign produced no statistics" >&2
  exit 1
fi

echo "afl-fuzz log: $LOG"

if [ "$status" -eq 124 ]; then
  echo "afl-fuzz smoke completed after ${FUZZ_SECONDS}s"
  exit 0
fi

if [ "$status" -ne 0 ]; then
  tail -n 80 "$LOG" >&2
fi

exit "$status"
