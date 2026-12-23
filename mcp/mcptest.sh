#!/bin/sh
# Security and protocol tests for /bin/mcp: compiles mcp.b with an Inferno limbo, runs it under
# a headless emu, feeds it JSON-RPC lines, and checks every answer (and every non-answer).
#
#   INFERNO=~/Repo/infernode-amd64 sh mcp/mcptest.sh [case ...]
#
# Needs jq, mkfifo and an Inferno tree with Linux/amd64/bin/limbo and emu/Linux/o.emu.

INFERNO=${INFERNO:-$HOME/Repo/infernode-amd64}
LIMBO=$INFERNO/Linux/amd64/bin/limbo
EMU=$INFERNO/emu/Linux/o.emu
SRC=$(cd "$(dirname "$0")" && pwd)/mcp.b
WORK=$(mktemp -d "${TMPDIR:-/tmp}/mcptest.XXXXXX")
trap 'rm -rf "$WORK"' EXIT INT TERM

fails=0
passes=0

"$LIMBO" -I"$INFERNO/module" -gw -o "$WORK/mcp.dis" "$SRC" 2>&1 | grep -v 'not referenced' >&2
[ -f "$WORK/mcp.dis" ] || { echo "FAIL: mcp.b does not compile" >&2; exit 1; }

# A tree unioned before the emu's /: srv/ holds gefs.ctl and, on srv/stall, a pipe(3) whose
# data1 takes a Tversion and never answers it; bin/ holds rc.dis when a case wants one.
mkdir -p "$WORK/root/srv/stall" "$WORK/root/bin"

# The escapee: a command that leaves its process group for one of its own and spawns a process
# that beats on /beat until killed, as kill_escape_test's chains do.
cat > "$WORK/escapee.b" <<'EOF2'
implement Escapee;

include "sys.m";
	sys: Sys;
include "draw.m";

Escapee: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	sys->pctl(Sys->NEWPGRP, nil);
	spawn beat();
	<-chan of int;
}

beat()
{
	fd := sys->open("/beat", Sys->OWRITE);
	for(n := 0; fd != nil; n++) {
		sys->fprint(fd, "%d\n", n);
		sys->sleep(100);
	}
}
EOF2
"$LIMBO" -I"$INFERNO/module" -gw -o "$WORK/escapee.dis" "$WORK/escapee.b" >&2
[ -f "$WORK/escapee.dis" ] || { echo "FAIL: the escapee does not compile" >&2; exit 1; }

# run HOLD < requests > answers: one emu, its stdin a host fifo held open HOLD seconds after
# the last request, its stdout a host file.
run()
{
	hold=$1
	cat > "$WORK/in"
	rm -f "$WORK/req" "$WORK/out"
	mkfifo "$WORK/req"
	: > "$WORK/out"
	{ cat "$WORK/in"; sleep "$hold"; } > "$WORK/req" &
	feeder=$!
	start=$(date +%s)
	timeout "${LIMIT:-30}" "$EMU" -c0 -r"$INFERNO" /dis/sh.dis -c \
		"bind '#U*' /n/client; bind -b /n/client$WORK/root /; bind '#|' /srv/stall; /n/client$WORK/mcp.dis < /n/client$WORK/req > /n/client$WORK/out" \
		</dev/null >"$WORK/err" 2>&1
	echo $(( $(date +%s) - start )) > "$WORK/elapsed"
	kill "$feeder" 2>/dev/null
	wait "$feeder" 2>/dev/null
	cat "$WORK/out"
}

# run_live HOLD GEN > answers: as run, but GEN writes to the server while it runs, so its sleeps
# are real gaps between requests and it can look at the host while the server works.
run_live()
{
	hold=$1
	rm -f "$WORK/req" "$WORK/out"
	mkfifo "$WORK/req"
	: > "$WORK/out"
	{ "$2"; sleep "$hold"; } > "$WORK/req" &
	feeder=$!
	start=$(date +%s)
	timeout "${LIMIT:-30}" "$EMU" -c0 -r"$INFERNO" /dis/sh.dis -c \
		"bind '#U*' /n/client; bind -b /n/client$WORK/root /; bind '#|' /srv/stall; /n/client$WORK/mcp.dis < /n/client$WORK/req > /n/client$WORK/out" \
		</dev/null >"$WORK/err" 2>&1
	echo $(( $(date +%s) - start )) > "$WORK/elapsed"
	kill "$feeder" 2>/dev/null
	wait "$feeder" 2>/dev/null
	cat "$WORK/out"
}

elapsed() { cat "$WORK/elapsed"; }

pass() { passes=$((passes + 1)); echo "ok   $1"; }
fail() { fails=$((fails + 1)); echo "FAIL $1: $2"; cat "$WORK/out" "$WORK/err" | grep -v 'fsqid: top-bit' | cut -c1-300 | head -20 | sed 's/^/     | /'; }

# answer ID: the one answer for that id (empty if none).
answer() { jq -c "select(.id == $1)" "$WORK/out" 2>/dev/null; }

# Every line the server writes must be one JSON-RPC 2.0 object: anything else breaks framing.
allvalid()
{
	while IFS= read -r line; do
		printf '%s\n' "$line" | jq -e 'type == "object" and .jsonrpc == "2.0"' >/dev/null 2>&1 || return 1
	done < "$WORK/out"
	return 0
}

call() # call ID NAME ARGS-JSON
{
	printf '{"jsonrpc":"2.0","id":%s,"method":"tools/call","params":{"name":"%s","arguments":%s}}\n' "$1" "$2" "$3"
}

ping() { printf '{"jsonrpc":"2.0","id":%s,"method":"ping"}\n' "$1"; }

stall() # a tools/call that blocks in mount(2) on the stalled server until cancelled
{
	call "$1" fog_ns_mount "{\"source\":\"/srv/stall/data1\",\"mountpoint\":\"/n/client\"${2:+,\"session_id\":\"$2\"}}"
}

case_ping()
{
	ping 1 | run 1
	[ "$(answer 1 | jq -c .result)" = '{}' ] && allvalid && pass ping || fail ping "no empty result"
}

# Closing stdin with a call in flight must end the server, not leave it blocked forever.
case_eof_inflight()
{
	stall 1 | LIMIT=20 run 0
	[ "$(elapsed)" -lt 8 ] && allvalid && pass eof_inflight || fail eof_inflight "took $(elapsed)s to exit after EOF"
}

case_eof_finished()
{
	call 1 fog_ns_check '{"root":"/n","path":"x"}' | LIMIT=20 run 0
	[ "$(elapsed)" -lt 8 ] && pass eof_finished || fail eof_finished "took $(elapsed)s to exit after EOF"
}

# Two calls queued on one session must both be answered: the dispatcher may not block on the actor.
case_session_pipeline()
{
	{
		call 1 fog_ns_check '{"root":"/n","path":"a","session_id":"s"}'
		call 2 fog_ns_check '{"root":"/n","path":"b","session_id":"s"}'
		call 3 fog_ns_check '{"root":"/n","path":"c","session_id":"s"}'
		ping 4
	} | run 3
	[ -n "$(answer 1)" ] && [ -n "$(answer 2)" ] && [ -n "$(answer 3)" ] && [ -n "$(answer 4)" ] && allvalid &&
		pass session_pipeline || fail session_pipeline "a queued session call went unanswered"
}

# A stalled session call must not stall the server or the other sessions.
case_session_stall()
{
	{
		stall 1 s
		call 2 fog_ns_check '{"root":"/n","path":"b","session_id":"s"}'
		call 3 fog_ns_check '{"root":"/n","path":"c","session_id":"t"}'
		ping 4
	} | run 3
	[ -z "$(answer 1)" ] && [ -z "$(answer 2)" ] && [ -n "$(answer 3)" ] && [ -n "$(answer 4)" ] && allvalid &&
		pass session_stall || fail session_stall "a stalled session held up the server"
}

# notifications/cancelled names the request by requestId (MCP); the cancelled call is never answered.
case_cancel()
{
	{
		stall 1
		sleep 1
		printf '%s\n' '{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":1,"reason":"test"}}'
		sleep 1
		stall 2 s
		sleep 1
		printf '%s\n' '{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":2}}'
		call 3 fog_ns_check '{"root":"/n","path":"after","session_id":"s"}'
		printf '%s\n' '{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":99}}'
		ping 4
	} | run 3
	[ -z "$(answer 1)" ] && [ -z "$(answer 2)" ] && [ "$(answer 3 | jq -r .result.structuredContent.resolved)" = /n/after ] &&
		[ -n "$(answer 4)" ] && allvalid && pass cancel || fail cancel "cancellation by requestId did not free the call or its session"
}

# Request ids are unique among requests in flight (JSON-RPC 2.0), and MCP ids are never null.
case_duplicate_id()
{
	{
		stall 7
		sleep 1
		call 7 fog_ns_check '{"root":"/n","path":"x"}'
		printf '%s\n' '{"jsonrpc":"2.0","id":null,"method":"ping"}'
		ping 8
	} | run 2
	[ "$(answer 7 | jq -r .error.code)" = -32600 ] && [ "$(answer null | jq -r .error.code)" = -32600 ] &&
		[ -n "$(answer 8)" ] && allvalid && pass duplicate_id || fail duplicate_id "a duplicate or null id was accepted"
}

# Only so many calls and sessions at once: the rest are refused, not queued without bound.
case_limits()
{
	{
		i=100
		while [ $i -le 120 ]; do call $i fog_ns_check "{\"root\":\"/n\",\"path\":\"x\",\"session_id\":\"s$i\"}"; i=$((i + 1)); done
		sleep 1
		i=1
		while [ $i -le 40 ]; do stall $i; i=$((i + 1)); done
		ping 200
	} | run 4
	sessions=$(jq -c 'select(.id >= 100 and .id <= 120 and (.error.message // "" | test("too many sessions")))' "$WORK/out" | wc -l)
	answered=$(jq -c 'select(.id >= 100 and .id <= 115 and .result.structuredContent.resolved == "/n/x")' "$WORK/out" | wc -l)
	busy=$(jq -c 'select(.id >= 1 and .id <= 40 and (.error.message // "" | test("too many requests in flight")))' "$WORK/out" | wc -l)
	[ "$sessions" -eq 5 ] && [ "$answered" -eq 16 ] && [ "$busy" -eq 8 ] && [ -n "$(answer 200)" ] && allvalid &&
		pass limits || fail limits "session refusals=$sessions (want 5), session answers=$answered (want 16), busy=$busy (want 8)"
}

# A label or target with a newline would be a second ctl command: refuse it, write nothing.
case_gefs_injection()
{
	: > "$WORK/root/srv/gefs.ctl"
	{
		call 1 fog_gefs_snap '{"op":"fork","label":"base\nremove all","target":"x"}'
		call 2 fog_gefs_snap '{"op":"fork","label":"base","target":"x y"}'
		call 3 fog_gefs_snap '{"op":"remove","label":"base"}'
		call 4 fog_gefs_snap '{"op":"fork","label":"base","target":"scratch-1"}'
		call 5 fog_rc '{"script":"x","scratch_label":"a\nsync"}'
	} | run 2
	ctl=$(cat "$WORK/root/srv/gefs.ctl")
	[ "$(answer 1 | jq .result.isError)" = true ] && [ "$(answer 2 | jq .result.isError)" = true ] &&
		[ "$(answer 3 | jq .result.isError)" = true ] && [ "$(answer 4 | jq .result.isError)" = false ] &&
		[ "$(answer 5 | jq .result.isError)" = true ] &&
		[ "$ctl" = "fork base scratch-1" ] && allvalid && pass gefs_injection ||
		fail gefs_injection "ctl received: $(printf '%s' "$ctl" | od -c | head -3 | tr -s ' ')"
}

# A mountpoint names a place under /n or /work, as given, and never leaves it.
case_mountpoint()
{
	{
		call 1 fog_ns_mount '{"source":"/dis","mountpoint":"/n/client"}'
		call 2 fog_ns_mount '{"source":"/dis","mountpoint":"/n/../../dis"}'
		call 3 fog_ns_mount '{"source":"/dis","mountpoint":"/workshop"}'
		call 4 fog_ns_mount '{"source":"/dis","mountpoint":"/dis"}'
		call 5 fog_ns_mount '{"source":"/dis","mountpoint":"/n/client","mode":"sideways"}'
		call 6 fog_ns_mount '{"source":"/dis","mountpoint":"n/client"}'
	} | run 2
	[ "$(answer 1 | jq -r '.result.content[0].text')" = "bound /dis at /n/client" ] &&
		answer 2 | jq -r '.result.content[0].text' | grep -q ' /n/dis' &&
		[ "$(answer 3 | jq .result.isError)" = true ] && [ "$(answer 4 | jq .result.isError)" = true ] &&
		[ "$(answer 5 | jq .result.isError)" = true ] && [ "$(answer 6 | jq .result.isError)" = true ] &&
		allvalid && pass mountpoint || fail mountpoint "a mountpoint resolved outside /n or /work, or wrongly"
}

# A mount in a session stays in that session's namespace, and in no other.
case_session_isolation()
{
	{
		call 1 fog_ns_mount '{"source":"/dis","mountpoint":"/n/client","session_id":"a"}'
		call 2 fog_rc '{"script":"ls /n/client/sh.dis","session_id":"a"}'
		call 3 fog_rc '{"script":"ls /n/client/sh.dis","session_id":"b"}'
		call 4 fog_rc '{"script":"ls /n/client/sh.dis"}'
	} | run 3
	answer 2 | jq -r '.result.content[0].text' | grep -q '^/n/client/sh.dis' &&
		! answer 3 | jq -r '.result.content[0].text' | grep -q '^/n/client/sh.dis' &&
		! answer 4 | jq -r '.result.content[0].text' | grep -q '^/n/client/sh.dis' &&
		allvalid && pass session_isolation || fail session_isolation "a session's mount leaked, or did not persist"
}

# fog_rc must run the script, or say it did not: never report success for work not done.
case_rc_missing()
{
	rm -f "$WORK/root/bin/rc.dis"
	call 1 fog_rc '{"script":"echo hi"}' | run 2
	[ "$(answer 1 | jq .result.isError)" = true ] && allvalid && pass rc_missing || fail rc_missing "claimed success without rc"
}

case_rc_runs()
{
	{
		call 1 fog_rc '{"script":"echo one"}'
		call 2 fog_rc '{"script":"echo two"}'
		call 3 fog_rc '{"script":"echo \u0027quote\\back\u0027; /nonexistent-command"}'
	} | run 3
	[ "$(answer 1 | jq -r '.result.content[0].text')" = one ] && [ "$(answer 2 | jq -r '.result.content[0].text')" = two ] &&
		[ "$(answer 3 | jq .result.isError)" = true ] && answer 3 | jq -r '.result.content[0].text' | grep -q 'quote\\back' &&
		allvalid && pass rc_runs || fail rc_runs "scripts did not each get their own output and status"
}

# A cancelled tool is killed with every process group it made: kill_escape_test's way out of a
# group kill, a tool that takes a new process group and leaves a process running in it, does not
# outlive the cancel. The tool, run as fog_rc's rc, writes a beat a tenth of a second.
escapee()
{
	call 1 fog_rc '{"script":"escape"}'
	sleep 2
	wc -c < "$WORK/root/beat" > "$WORK/beats"
	printf '%s\n' '{"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":1}}'
	sleep 1
	wc -c < "$WORK/root/beat" >> "$WORK/beats"
	sleep 2
	wc -c < "$WORK/root/beat" >> "$WORK/beats"
	ping 2
}

case_cancel_escape()
{
	: > "$WORK/root/beat"
	run_live 1 escapee > /dev/null
	set -- $(cat "$WORK/beats")
	[ "$1" -gt 0 ] && [ "$2" = "$3" ] && [ -z "$(answer 1)" ] && [ -n "$(answer 2)" ] && allvalid &&
		pass cancel_escape || fail cancel_escape "beats before, 1 s and 3 s after the cancel: $*"
}

# The namespace resource is the worker's own namespace, not pid 1's.
case_ns_resource()
{
	printf '%s\n' '{"jsonrpc":"2.0","id":1,"method":"resources/read","params":{"uri":"fog://namespace/mounts"}}' | run 2
	text=$(answer 1 | jq -r '.result.contents[0].text')
	[ -n "$text" ] && [ "$text" != "namespace view unavailable" ] && allvalid && pass ns_resource ||
		fail ns_resource "no namespace view"
}

# Paths: NUL and other control characters are refused; \u escapes decode.
case_paths()
{
	{
		call 1 fog_ns_check '{"root":"/n","path":"a\u0000b"}'
		call 2 fog_ns_check '{"root":"/n","path":"\u0041\u00e9\ud83d\ude00"}'
		call 3 fog_ns_check '{"root":"/n","path":"../../../.."}'
		call 4 fog_ns_check '{"root":"n","path":"x"}'
		call 5 fog_ns_mount '{"source":"/dis\u0000","mountpoint":"/n/client"}'
	} | run 2
	[ "$(answer 1 | jq .result.isError)" = true ] &&
		[ "$(answer 2 | jq -r .result.structuredContent.resolved)" = "/n/Aé😀" ] &&
		[ "$(answer 3 | jq -r .result.structuredContent.resolved)" = /n ] &&
		[ "$(answer 4 | jq .result.isError)" = true ] && [ "$(answer 5 | jq .result.isError)" = true ] &&
		allvalid && pass paths || fail paths "a control character got through, or an escape did not decode"
}

# Malformed JSON gets -32700 and the server keeps going; what it writes is always valid JSON.
case_parser()
{
	{
		printf '%s\n' '{"jsonrpc":"2.0","id":-,"method":"ping"}'
		printf '%s\n' '{"jsonrpc":"2.0","id":1e+-.,"method":"ping"}'
		printf '%s\n' '{"jsonrpc":"2.0","id":01,"method":"ping"}'
		printf '{"jsonrpc":"2.0","id":5,"method":"ping","params":{"x":"a\001b"}}\n'
		printf '%s\n' '{"jsonrpc":"2.0","id":6,"method":"ping","params":{"x":"\q"}}'
		printf '%s\n' '{"jsonrpc":"2.0","id":7,"method":"ping","params":{"x":"\u12"}}'
		awk 'BEGIN { s = ""; for (i = 0; i < 100000; i++) s = s "["; print "{\"jsonrpc\":\"2.0\",\"id\":8,\"method\":\"ping\",\"params\":" s }'
		printf '%s\n' '{"jsonrpc":"2.0","id":-1.5e3,"method":"ping"}'
		ping '"str\"id"'
		ping 9
	} | run 3
	parse=$(jq -c 'select(.error.code == -32700)' "$WORK/out" | wc -l)
	[ "$parse" -eq 7 ] && [ -n "$(answer -1500)" ] && [ -n "$(answer '"str\"id"')" ] && [ -n "$(answer 9)" ] && allvalid &&
		pass parser || fail parser "parse errors=$parse (want 7)"
}

# A frame past 1 MiB is answered with one -32600 and dropped, without holding it in memory.
case_oversize()
{
	{
		awk 'BEGIN { s = "x"; while (length(s) < 4194304) s = s s; print "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\",\"params\":{\"x\":\"" s "\"}}" }'
		ping 2
	} | run 3
	big=$(jq -c 'select(.error.code == -32600 and (.error.message | test("too large")))' "$WORK/out" | wc -l)
	[ "$big" -eq 1 ] && [ -z "$(answer 1)" ] && [ -n "$(answer 2)" ] && allvalid && pass oversize ||
		fail oversize "too-large answers=$big"
}

# The platform under /bin/mcp: infernode's own adversarial tests of the emu it runs on, each in
# an emu of its own under the interpreter and the JIT, judged by its output as infernode's
# tests/host scripts judge it. A kill escaped, a dead 9P server holding its killer or the
# killed, a hostile Styx client of export(2) and of styxservers(2), an export's fid and request
# limits, a hostile handshake, and node authentication that must fail closed.
platform()
{
	for c in 0 1; do
		timeout "${PLATFORM_LIMIT:-300}" "$EMU" -c$c -r"$INFERNO" /dis/sh.dis -c \
			"/dis/tests/$1.dis -v; echo halt > /dev/sysctl" </dev/null >"$WORK/out" 2>&1
		: > "$WORK/err"
		if ! grep -q '^PASS$' "$WORK/out" || grep -q -- '--- FAIL\|SEGV: addr=\|BUS: addr=\|panic:\|Broken:' "$WORK/out"; then
			fail "platform_$1" "-c$c"
			return
		fi
	done
	pass "platform_$1"
}

for t in kill_escape_test kill_deadserver_test export_hostile_test export_limits styxservers_hostile_test handshake_fuzz_test authneg_test; do
	eval "case_platform_$t() { platform $t; }"
done

# sysfuzz: random system calls from many Progs at once, killed at random, against the emu's
# name spaces, channels, devices, a mount of a 9P server that lies and the export behind a
# mount; fixed seeds, as infernode's CI runs them, on the host's root and on an exported one.
case_platform_sysfuzz()
{
	if (cd "$INFERNO" && ROOT="$INFERNO" python3 tools/sysfuzz -n 6 -s 100 -j 2 -t 15 &&
		ROOT="$INFERNO" python3 tools/sysfuzz -n 4 -s 200 -j 2 -t 15 -d) > "$WORK/out" 2>&1; then
		pass platform_sysfuzz
	else
		: > "$WORK/err"
		fail platform_sysfuzz "a seed failed: see $INFERNO/tmp/sysfuzz/fail"
	fi
}

cases=${*:-"ping eof_inflight eof_finished session_pipeline session_stall cancel cancel_escape duplicate_id limits gefs_injection mountpoint session_isolation rc_missing rc_runs ns_resource paths parser oversize platform_kill_escape_test platform_kill_deadserver_test platform_export_hostile_test platform_export_limits platform_styxservers_hostile_test platform_handshake_fuzz_test platform_authneg_test platform_sysfuzz"}
for c in $cases; do
	case $c in
	session_isolation|rc_runs) cp "$INFERNO/dis/sh.dis" "$WORK/root/bin/rc.dis" ;;
	cancel_escape) cp "$WORK/escapee.dis" "$WORK/root/bin/rc.dis" ;;
	*) rm -f "$WORK/root/bin/rc.dis" ;;
	esac
	"case_$c"
done
echo "$passes passed, $fails failed"
[ "$fails" -eq 0 ]
