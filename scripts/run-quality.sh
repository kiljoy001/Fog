#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

# No argument runs the build, tests, security checks, coverage and CRAP gates; --full adds every mutation scope, the
# Coyote interleavings, the fuzz campaigns and WASI conformance; --mutate SCOPE, --coyote, --fuzz,
# --conformance and --security run one alone (--security with the security tests, as the gate's
# security job runs it).
MODE=quality
SCOPE=""
case "${1:-}" in
  "") ;;
  --full) MODE=full ;;
  --mutate) MODE=mutate; SCOPE="${2:?--mutate needs a scope}" ;;
  --coyote) MODE=coyote ;;
  --fuzz) MODE=fuzz ;;
  --conformance) MODE=conformance ;;
  --security) MODE=security ;;
  *) echo "usage: $0 [--full | --mutate SCOPE | --coyote | --fuzz | --conformance | --security]" >&2; exit 2 ;;
esac

MIN_LINE="${MIN_LINE:-25}"
MIN_BRANCH="${MIN_BRANCH:-10}"
CRAP_LIMIT="${CRAP_LIMIT:-30}"
MIN_MUTATION="${MIN_MUTATION:-100}"

step() { printf '\n\033[1m== %s\033[0m\n' "$1"; }

quality() {
  step "build"
  dotnet build Fog.sln -c Release -v minimal

  mkdir -p .artifacts/coverage
  rm -f .artifacts/coverage/merged.json .artifacts/coverage/dotnet.xml

  coverage_test() {
    local project="$1"
    local format="$2"
    local output="$3"
    local merge_args=()

    if [ -f "$ROOT/.artifacts/coverage/merged.json" ]; then
      merge_args+=(/p:MergeWith="$ROOT/.artifacts/coverage/merged.json")
    fi

    dotnet test "$project" \
      -c Release --no-build -v minimal \
      /p:CollectCoverage=true \
      /p:CoverletOutputFormat="$format" \
      /p:CoverletOutput="$output" \
      "${merge_args[@]}" \
      "${resource_filter[@]}" \
      /p:Include="[NinePSharp.Fog*]*" \
      /p:Exclude="[*.Tests]*%2c[*.Fuzzer]*" \
      /p:ExcludeByFile="**/NinePSharp.Fog.Security/Generated/*.cs"
  }

  # A scenario tagged for a resource boots or launches it on this machine. Each tag is filtered
  # out only when the resource is not configured; with it configured the scenario runs, so an
  # explicit setting that names a missing file or binary fails loudly instead of leaving it out.
  local resource_filter=()
  local filter_parts=()

  if [ -z "${FOG_9FRONT_ISO:-}" ] && [ ! -e "${HOME:-/nonexistent}/9front/current.iso" ]; then
    filter_parts+=("Category!=needs_9front")
    echo "9front: no ISO configured; filtering out tests tagged @needs_9front"
  else
    echo "9front: ISO configured; tests tagged @needs_9front run"
  fi

  if [ -z "${FOG_DRAWTERM:-}" ] && ! command -v drawterm >/dev/null 2>&1; then
    filter_parts+=("Category!=needs_drawterm")
    echo "drawterm: no binary on the path and no FOG_DRAWTERM; filtering out tests tagged @needs_drawterm"
  else
    echo "drawterm: configured; tests tagged @needs_drawterm run"
  fi

  if [ -z "${FOG_SWTPM:-}" ] && ! command -v swtpm >/dev/null 2>&1; then
    filter_parts+=("Category!=needs_swtpm")
    echo "swtpm: no binary on the path and no FOG_SWTPM; filtering out tests tagged @needs_swtpm"
  else
    echo "swtpm: configured; tests tagged @needs_swtpm run"
  fi

  if [ -z "${FOG_OPENSSL:-}" ] && ! command -v openssl >/dev/null 2>&1; then
    filter_parts+=("Category!=needs_openssl")
    echo "openssl: no binary on the path and no FOG_OPENSSL; filtering out tests tagged @needs_openssl"
  else
    echo "openssl: configured; tests tagged @needs_openssl run"
  fi

  if [ ${#filter_parts[@]} -gt 0 ]; then
    local expression="${filter_parts[0]}"
    for part in "${filter_parts[@]:1}"; do
      expression+="&$part"
    done

    resource_filter=(--filter "$expression")
  fi

  step "Fog tests"
  coverage_test NinePSharp.Fog.Tests/NinePSharp.Fog.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Server.Tests/NinePSharp.Fog.Server.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Namespaces.Tests/NinePSharp.Fog.Namespaces.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Security.Tests/NinePSharp.Fog.Security.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Auth.Tests/NinePSharp.Fog.Auth.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Rc.Tests/NinePSharp.Fog.Rc.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Thread.Tests/NinePSharp.Fog.Thread.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Wasm.Tests/NinePSharp.Fog.Wasm.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Dis.Tests/NinePSharp.Fog.Dis.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Membership.Tests/NinePSharp.Fog.Membership.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.ProcessGrains.Tests/NinePSharp.Fog.ProcessGrains.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Gefs.Tests/NinePSharp.Fog.Gefs.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Host.Tests/NinePSharp.Fog.Host.Tests.csproj json "$ROOT/.artifacts/coverage/merged.json"
  coverage_test NinePSharp.Fog.Kernel.Tests/NinePSharp.Fog.Kernel.Tests.csproj cobertura "$ROOT/.artifacts/coverage/dotnet.xml"

  security

  step "gate self-tests"
  python3 tools/test_crap.py
  python3 tools/test_coverage_report.py
  python3 tools/test_mutation_summary.py

  step "coverage thresholds"
  python3 tools/coverage_gate.py --min-line "$MIN_LINE" --min-branch "$MIN_BRANCH"

  step "CRAP score"
  python3 tools/crap.py \
    --threshold "$CRAP_LIMIT" --fail-over "$CRAP_LIMIT" \
    --accepted quality/crap-accepted.json \
    --json .artifacts/crap-dotnet.json
}

# The security TCB and the agent-facing MCP server. Dafny's proofs are checked, and the C# the
# build compiles must be what this spec translates to: a spec edited without regenerating, or
# generated code edited by hand, fails here. (Coverage leaves Generated/ out: it is the Dafny
# runtime and the translation, whose properties the proofs carry, not code tests are written for.)
# The MCP harness runs mcp.b under a headless Inferno emu. Both tools are required, not filtered
# out when missing: a gate that skips its security checks without failing would pass unchecked.
security() {
  local dafny="${FOG_DAFNY:-$(command -v dafny || echo "$HOME/.dotnet/tools/dafny")}"
  local inferno="${FOG_INFERNO:-$HOME/Repo/infernode-amd64}"
  local spec=NinePSharp.Fog.Security/FogSecurity.dfy
  local generated=NinePSharp.Fog.Security/Generated/FogSecurity.cs

  step "Dafny: verify the FogSecurity spec"
  [ -x "$dafny" ] || { echo "FAIL: no dafny at $dafny (set FOG_DAFNY)" >&2; return 1; }
  if grep -nE '\bassume\b|\{:axiom\}|\{:verify +false\}' "$spec"; then
    echo "FAIL: $spec assumes what it does not prove" >&2
    return 1
  fi
  "$dafny" verify "$spec"

  step "Dafny: the generated C# is the spec's translation"
  local fresh
  fresh="$(mktemp -d)"
  "$dafny" translate cs --include-runtime --no-verify "$spec" --output "$fresh/FogSecurity" >/dev/null
  if ! diff -q <(grep -v '^// Command-line arguments:' "$fresh/FogSecurity.cs") <(grep -v '^// Command-line arguments:' "$generated") >/dev/null; then
    rm -rf "$fresh"
    echo "FAIL: $generated is not what $spec translates to; regenerate it with:" >&2
    echo "  dafny translate cs --include-runtime $spec --output ${generated%.cs}" >&2
    return 1
  fi
  rm -rf "$fresh"

  step "MCP server security cases (Inferno emu)"
  [ -x "$inferno/Linux/amd64/bin/limbo" ] && [ -x "$inferno/emu/Linux/o.emu" ] ||
    { echo "FAIL: no Inferno limbo and emu under $inferno (set FOG_INFERNO)" >&2; return 1; }
  INFERNO="$inferno" sh mcp/mcptest.sh
}

mutate() {
  local tests="$1"
  local config="$2"
  local output=".artifacts/$3"
  rm -rf "$output"
  # Each test host's heap is held to 12 GiB, twice what a healthy one takes, so a mutant that adds
  # without end, as an awk Makefields counting down, runs out of memory in its own host in a minute
  # rather than taking the gate's 128 GB with it before its timeout.
  (cd "$tests" && DOTNET_GCHeapHardLimit=0x300000000 dotnet stryker --config-file "../$config" --reporter json --reporter progress --output "../$output" --skip-version-check --break-on-initial-test-failure --verbosity error ${STRYKER_CONCURRENCY:+--concurrency "$STRYKER_CONCURRENCY"})
  python3 tools/mutation_summary.py --output-dir "$output" --min-score "$MIN_MUTATION" --accepted-timeouts quality/stryker-timeouts.json
}

scope() {
  case "$1" in
    fog) mutate NinePSharp.Fog.Tests stryker-config-fog.json stryker-fog ;;
    fog-server) mutate NinePSharp.Fog.Server.Tests stryker-config-fog-server.json stryker-fog-server ;;
    fog-namespaces) mutate NinePSharp.Fog.Namespaces.Tests stryker-config-fog-namespaces.json stryker-fog-namespaces ;;
    fog-security) mutate NinePSharp.Fog.Security.Tests stryker-config-fog-security.json stryker-fog-security ;;
    # The keyfs tests need swtpm and python3 (for a stale socket); see NinePSharp.Fog.Auth.Tests.
    fog-auth) mutate NinePSharp.Fog.Auth.Tests stryker-config-fog-auth.json stryker-fog-auth ;;
    fog-rc) mutate NinePSharp.Fog.Rc.Tests stryker-config-fog-rc.json stryker-fog-rc ;;
    # Commands is mutated in four parts, each the files of a few of 9front's programs, so they run side by side.
    fog-commands) mutate NinePSharp.Fog.Rc.Tests stryker-config-fog-commands.json stryker-fog-commands ;;
    fog-commands-factotum) mutate NinePSharp.Fog.Rc.Tests stryker-config-fog-commands-factotum.json stryker-fog-commands-factotum ;;
    fog-commands-auth) mutate NinePSharp.Fog.Rc.Tests stryker-config-fog-commands-auth.json stryker-fog-commands-auth ;;
    fog-commands-net) mutate NinePSharp.Fog.Rc.Tests stryker-config-fog-commands-net.json stryker-fog-commands-net ;;
    fog-commands-srv) mutate NinePSharp.Fog.Rc.Tests stryker-config-fog-commands-srv.json stryker-fog-commands-srv ;;
    fog-commands-rimport) mutate NinePSharp.Fog.Rc.Tests stryker-config-fog-commands-rimport.json stryker-fog-commands-rimport ;;
    fog-commands-aan) mutate NinePSharp.Fog.Rc.Tests stryker-config-fog-commands-aan.json stryker-fog-commands-aan ;;
    fog-kernel) mutate NinePSharp.Fog.Kernel.Tests stryker-config-fog-kernel.json stryker-fog-kernel ;;
    fog-thread) mutate NinePSharp.Fog.Thread.Tests stryker-config-fog-thread.json stryker-fog-thread ;;
    fog-wasm) mutate NinePSharp.Fog.Wasm.Tests stryker-config-fog-wasm.json stryker-fog-wasm ;;
    fog-dis) mutate NinePSharp.Fog.Dis.Tests stryker-config-fog-dis.json stryker-fog-dis ;;
    fog-membership) mutate NinePSharp.Fog.Membership.Tests stryker-config-fog-membership.json stryker-fog-membership ;;
    fog-silo) mutate NinePSharp.Fog.Silo.Tests stryker-config-fog-silo.json stryker-fog-silo ;;
    fog-process-grains) mutate NinePSharp.Fog.ProcessGrains.Tests stryker-config-fog-process-grains.json stryker-fog-process-grains ;;
    fog-gefs) mutate NinePSharp.Fog.Gefs.Tests stryker-config-fog-gefs.json stryker-fog-gefs ;;
    fog-host) mutate NinePSharp.Fog.Host.Tests stryker-config-fog-host.json stryker-fog-host ;;
    fog-client) mutate NinePSharp.Fog.Rc.Tests stryker-config-fog-client.json stryker-fog-client ;;
    *) echo "unknown mutation scope: $1" >&2; exit 2 ;;
  esac
}

# Building NinePSharp.Fog.Coyote.Tests rewrites its output for Coyote (see its project file); a scenario
# whose assemblies were not rewritten fails, and here a scenario that did not run fails the gate too.
coyote() {
  step "Coyote interleavings"
  local output="$ROOT/.artifacts/coyote"
  rm -rf "$output"
  dotnet build NinePSharp.Fog.Coyote.Tests -c Release -v minimal -p:CopyLocalLockFileAssemblies=true -o "$output"
  dotnet test "$output/NinePSharp.Fog.Coyote.Tests.dll" --logger "trx;LogFileName=coyote.trx" --results-directory "$output/results"
  python3 - "$output/results/coyote.trx" <<'PY'
import sys
import xml.etree.ElementTree as tree

counters = tree.parse(sys.argv[1]).getroot().find("{*}ResultSummary/{*}Counters").attrib
if int(counters["notExecuted"]) or int(counters["passed"]) != int(counters["total"]):
    sys.exit(f"FAIL: Coyote ran {counters['passed']} of {counters['total']} scenarios; the rest were skipped or failed")
print(f"Coyote: {counters['passed']} scenarios explored")
PY
}

fuzz() {
  step "SharpFuzz/AFL fog record and transaction campaign"
  FUZZ_SECONDS="${FUZZ_SECONDS:-10}" bash scripts/fuzz.sh fog

  step "SharpFuzz/AFL fog control-fid campaign"
  FUZZ_SECONDS="${FUZZ_SECONDS:-10}" bash scripts/fuzz.sh fog-files

  step "SharpFuzz/AFL fog dispatcher session campaign"
  FUZZ_SECONDS="${FUZZ_SECONDS:-10}" bash scripts/fuzz.sh fog-dispatcher

  step "SharpFuzz/AFL WASM module admission campaign"
  FUZZ_SECONDS="${FUZZ_SECONDS:-10}" bash scripts/fuzz.sh fog-wasm

  step "SharpFuzz/AFL Dis module admission campaign"
  FUZZ_SECONDS="${FUZZ_SECONDS:-10}" bash scripts/fuzz.sh fog-dis

  step "SharpFuzz/AFL Dis load-through-the-namespace campaign"
  FUZZ_SECONDS="${FUZZ_SECONDS:-10}" bash scripts/fuzz.sh fog-dis-load

  step "SharpFuzz/AFL process state codec campaign"
  FUZZ_SECONDS="${FUZZ_SECONDS:-10}" bash scripts/fuzz.sh fog-process-state
}

conformance() {
  step "wasi-testsuite Preview 1 under fog-wasi, against the divergence ledger"
  bash scripts/wasi-testsuite.sh
}

case "$MODE" in
  quality) quality ;;
  full)
    quality
    step "mutation testing"
    for each in fog fog-server fog-namespaces fog-security fog-auth fog-rc fog-commands fog-commands-factotum fog-commands-auth fog-commands-net fog-commands-srv fog-commands-rimport fog-commands-aan fog-kernel fog-thread fog-wasm fog-dis fog-process-grains fog-membership fog-silo fog-gefs fog-host fog-client; do
      scope "$each"
    done
    coyote
    fuzz
    conformance
    ;;
  mutate)
    step "mutation testing: $SCOPE"
    scope "$SCOPE"
    ;;
  coyote) coyote ;;
  fuzz) fuzz ;;
  conformance) conformance ;;
  security)
    step "security tests"
    dotnet test NinePSharp.Fog.Security.Tests/NinePSharp.Fog.Security.Tests.csproj -c Release -v minimal
    dotnet test NinePSharp.Fog.Namespaces.Tests/NinePSharp.Fog.Namespaces.Tests.csproj -c Release -v minimal \
      --filter "FullyQualifiedName~BoundedNamespaceExportTests"
    security
    ;;
esac

printf '\n\033[32mquality pipeline passed\033[0m\n'
