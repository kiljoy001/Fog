implement Mcp;

#
# /bin/mcp — Model Context Protocol (MCP 2026-07-28 + 2025-11-25 legacy) server in Limbo.
#
# Concurrency & safety design:
#   - Single reader proc reads newline-delimited JSON-RPC 2.0 from stdin (fd 0).
#   - Single writer proc owns stdout (fd 1) exclusively via a typed channel (no interleaved frames).
#   - Dispatcher tracks active requests by id and handles cancellation via per-request channels.
#   - Each tools/call spawns an isolated worker proc that forks its own namespace
#     (Sys->FORKNS | Sys->NEWPGRP) before executing rc scripts or touching gefs scratchpads.
#

include "sys.m";
	sys: Sys;

include "draw.m";

include "bufio.m";
	bufio: Bufio;
	Iobuf: import bufio;

include "string.m";
	str: String;

Mcp: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

Command: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

PROTOCOL_LATEST: con "2026-07-28";
PROTOCOL_LEGACY: con "2025-11-25";

# JSON-RPC 2.0 & MCP error codes
ERR_PARSE: con -32700;
ERR_INVALID_REQ: con -32600;
ERR_METHOD_NOT_FOUND: con -32601;
ERR_INVALID_PARAMS: con -32602;
ERR_INTERNAL: con -32603;
ERR_UNSUPPORTED_PROTOCOL: con -32022;

MAX_LINE_BYTES: con 1048576; # 1 MiB bounded frame limit
MAX_ACTIVE: con 32;	# requests in flight at once
MAX_SESSIONS: con 16;	# session actors alive at once
SESSION_QUEUE: con 8;	# calls waiting on one session actor
MAX_DEPTH: con 64;	# JSON nesting
MAX_OUTPUT: con 65536;	# bytes of rc output returned
MAX_TOKEN: con 64;	# a gefs label or target
RC_PATH: con "/bin/rc.dis";

# Minimal JSON AST
JVal: adt {
	pick {
	Null =>
	Bool =>
		b: int;
	Num =>
		s: string;
	Str =>
		s: string;
	Arr =>
		a: array of ref JVal;
	Obj =>
		k: list of (string, ref JVal);
	}
};

ActiveReq: adt {
	id: string;
	cancel: chan of int;
};

SessionMsg: adt {
	idjson: string;
	name: string;
	args: ref JVal;
	cancel: chan of int;
	donech: chan of ref WorkerDone;
};

SessionActor: adt {
	sid: string;
	ch: chan of ref SessionMsg;
};

WorkerDone: adt {
	id: string;
	jsonResp: string;
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	bufio = load Bufio Bufio->PATH;
	str = load String String->PATH;
	if(bufio == nil || str == nil) {
		sys->fprint(sys->fildes(2), "mcp: failed to load bufio/string\n");
		raise "fail:load";
	}

	reqch := chan of string;
	respch := chan of string;
	donech := chan of ref WorkerDone;

	spawn reader(reqch, respch);
	spawn writer(respch);

	active: list of ref ActiveReq;
	sessions: list of ref SessionActor;

	for(;;) alt {
	line := <-reqch =>
		if(line == nil) {
			# EOF on stdin: cancel every request in flight and wait for each to finish, so no
			# worker is left blocked on donech; then stop the (now idle) session actors.
			for(l := active; l != nil; l = tl l)
				cancel((hd l).cancel);
			while(active != nil) {
				done := <-donech;
				active = removeactive(active, done.id);
			}
			for(s := sessions; s != nil; s = tl s)
				alt {
				(hd s).ch <-= nil => ;
				* => ;
				}
			respch <-= nil;
			return;
		}
		(active, sessions) = handleline(line, respch, donech, active, sessions);

	done := <-donech =>
		active = removeactive(active, done.id);
		if(done.jsonResp != nil)
			respch <-= done.jsonResp;
	}
}

# A cancel channel holds one cancel: sending never blocks, and a cancel sent before the
# worker looks is still there when it does.
cancel(c: chan of int)
{
	alt {
	c <-= 1 => ;
	* => ;
	}
}

cancelled(c: chan of int): int
{
	alt {
	<-c =>
		return 1;
	* =>
		return 0;
	}
}

reader(reqch: chan of string, respch: chan of string)
{
	in := bufio->fopen(sys->fildes(0), Bufio->OREAD);
	if(in == nil) {
		reqch <-= nil;
		return;
	}
	# A frame is held only up to MAX_LINE_BYTES; the rest of an oversized one is read and dropped.
	buf := array[MAX_LINE_BYTES] of byte;
	for(;;) {
		n := 0;
		over := 0;
		c: int;
		while((c = in.getb()) >= 0 && c != '\n') {
			if(n < len buf)
				buf[n++] = byte c;
			else
				over = 1;
		}
		if(c < 0 && n == 0 && !over) {
			reqch <-= nil;
			return;
		}
		if(over) {
			respch <-= mkerror("null", ERR_INVALID_REQ, "frame too large", nil);
		} else {
			line := trimcrlf(string buf[0:n]);
			if(line != "")
				reqch <-= line;
		}
		if(c < 0) {
			reqch <-= nil;
			return;
		}
	}
}

writer(respch: chan of string)
{
	out := bufio->fopen(sys->fildes(1), Bufio->OWRITE);
	if(out == nil)
		return;
	for(;;) {
		msg := <-respch;
		if(msg == nil) {
			out.flush();
			return;
		}
		out.puts(msg + "\n");
		out.flush();
	}
}

handleline(line: string, respch: chan of string, donech: chan of ref WorkerDone, active: list of ref ActiveReq, sessions: list of ref SessionActor): (list of ref ActiveReq, list of ref SessionActor)
{
	(v, err) := parsejson(line);
	if(err != nil || v == nil) {
		respch <-= mkerror("null", ERR_PARSE, "Parse error", nil);
		return (active, sessions);
	}

	pick o := v {
	Obj =>
		;
	* =>
		respch <-= mkerror("null", ERR_INVALID_REQ, "Invalid Request", nil);
		return (active, sessions);
	}

	rpcver := getstr(v, "jsonrpc");
	if(rpcver != "2.0") {
		respch <-= mkerror("null", ERR_INVALID_REQ, "jsonrpc must be 2.0", nil);
		return (active, sessions);
	}

	method := getstr(v, "method");
	if(method == nil) {
		respch <-= mkerror("null", ERR_INVALID_REQ, "missing method", nil);
		return (active, sessions);
	}

	(hasid, idjson) := getrawid(v);

	# Notifications (no id)
	if(!hasid) {
		if(method == "notifications/cancelled") {
			# MCP names the cancelled request by params.requestId.
			(has, tid) := getrawidfield(getfield(v, "params"), "requestId");
			if(has)
				cancelactive(active, tid);
		}
		# notifications/initialized (legacy 2025-11-25) and others: no response
		return (active, sessions);
	}

	# MCP request ids are a string or a number, never null.
	if(idjson == "null") {
		respch <-= mkerror("null", ERR_INVALID_REQ, "request id must not be null", nil);
		return (active, sessions);
	}

	# MCP 2026-07-28 per-request protocol version check in params._meta
	params := getfield(v, "params");
	if(method != "server/discover" && method != "initialize") {
		reqver := getmetaversion(params);
		if(reqver != nil && !issupportedversion(reqver)) {
			data := "{\"supported\":[\"" + PROTOCOL_LATEST + "\",\"" + PROTOCOL_LEGACY + "\"],\"requested\":" + jstr(reqver) + "}";
			respch <-= mkerror(idjson, ERR_UNSUPPORTED_PROTOCOL, "Unsupported protocol version", data);
			return (active, sessions);
		}
	}

	# Fast synchronous protocol methods
	if(method == "server/discover") {
		respch <-= mkresult(idjson, discoverjson());
		return (active, sessions);
	}
	if(method == "initialize") {
		reqver := getstr(params, "protocolVersion");
		if(reqver != nil && !issupportedversion(reqver)) {
			data := "{\"supported\":[\"" + PROTOCOL_LATEST + "\",\"" + PROTOCOL_LEGACY + "\"]}";
			respch <-= mkerror(idjson, ERR_UNSUPPORTED_PROTOCOL, "Unsupported protocol version", data);
			return (active, sessions);
		}
		respch <-= mkresult(idjson, initializejson(reqver));
		return (active, sessions);
	}
	if(method == "ping") {
		respch <-= mkresult(idjson, "{}");
		return (active, sessions);
	}
	if(method == "tools/list") {
		respch <-= mkresult(idjson, toolslistjson());
		return (active, sessions);
	}
	if(method == "resources/list") {
		respch <-= mkresult(idjson, resourceslistjson());
		return (active, sessions);
	}

	# Concurrent isolated methods (spawned with own namespace + cancellation channel)
	if(method == "tools/call" || method == "resources/read") {
		# JSON-RPC ids are unique among requests in flight: a reused one would take another's cancel.
		if(findactive(active, idjson)) {
			respch <-= mkerror(idjson, ERR_INVALID_REQ, "duplicate request id", nil);
			return (active, sessions);
		}
		if(len active >= MAX_ACTIVE) {
			respch <-= mkerror(idjson, ERR_INTERNAL, "busy: too many requests in flight", nil);
			return (active, sessions);
		}
	}
	if(method == "tools/call") {
		cch := chan[1] of int;
		name := getstr(params, "name");
		args := getfield(params, "arguments");
		sid := getstr(args, "session_id");
		if(sid != nil && sid != "") {
			sch := findsess(sessions, sid);
			if(sch == nil) {
				if(len sessions >= MAX_SESSIONS) {
					respch <-= mkerror(idjson, ERR_INTERNAL, "busy: too many sessions", nil);
					return (active, sessions);
				}
				sch = chan[SESSION_QUEUE] of ref SessionMsg;
				sessions = ref SessionActor(sid, sch) :: sessions;
				spawn sessionproc(sch);
			}
			# The dispatcher never waits on an actor: a full queue is refused.
			alt {
			sch <-= ref SessionMsg(idjson, name, args, cch, donech) =>
				active = ref ActiveReq(idjson, cch) :: active;
			* =>
				respch <-= mkerror(idjson, ERR_INTERNAL, "busy: session queue full", nil);
			}
		} else {
			active = ref ActiveReq(idjson, cch) :: active;
			spawn toolworker(idjson, params, cch, donech);
		}
		return (active, sessions);
	}
	if(method == "resources/read") {
		cch := chan[1] of int;
		active = ref ActiveReq(idjson, cch) :: active;
		spawn resourceworker(idjson, params, cch, donech);
		return (active, sessions);
	}

	respch <-= mkerror(idjson, ERR_METHOD_NOT_FOUND, "Method not found: " + method, nil);
	return (active, sessions);
}

#
# Persistent session namespace actor:
#   Holds one isolated FORKNS namespace across multiple tool calls for the same session_id,
#   so fog_ns_mount can mount application 9P namespaces and subsequent fog_rc calls see them.
#
sessionproc(sch: chan of ref SessionMsg)
{
	sys->pctl(Sys->FORKNS | Sys->NEWPGRP, nil);
	for(;;) {
		m := <-sch;
		if(m == nil)
			return;
		if(cancelled(m.cancel)) {
			m.donech <-= ref WorkerDone(m.idjson, nil);
			continue;
		}
		if(m.name == nil) {
			m.donech <-= ref WorkerDone(m.idjson, mkerror(m.idjson, ERR_INVALID_PARAMS, "missing tool name", nil));
			continue;
		}
		m.donech <-= ref WorkerDone(m.idjson, awaittool(m.idjson, m.name, m.args, m.cancel));
	}
}

# Run one tool and wait for its result or a cancel; a cancelled tool's process group is killed.
awaittool(idjson: string, name: string, args: ref JVal, cancelch: chan of int): string
{
	workch := chan[1] of string;
	pidch := chan[1] of int;
	spawn runtool(name, args, workch, pidch);
	pid := <-pidch;
	alt {
	res := <-workch =>
		return mkresult(idjson, res);
	<-cancelch =>
		killtree(pid);
		return nil;
	}
}

# A tool's process group and every group made under it: a tool that took a new group of its own
# is not left running by its cancel, as a killgrp would leave it (prog(3)).
killtree(pid: int)
{
	for(l := "/prog/" :: "/proc/" :: nil; l != nil; l = tl l) {
		fd := sys->open(hd l + string pid + "/ctl", Sys->OWRITE);
		if(fd != nil) {
			sys->fprint(fd, "killtree");
			return;
		}
	}
}

findsess(sessions: list of ref SessionActor, sid: string): chan of ref SessionMsg
{
	for(l := sessions; l != nil; l = tl l) {
		s := hd l;
		if(s.sid == sid)
			return s.ch;
	}
	return nil;
}

#
# Isolated tool execution worker:
#   1. Forks its own Plan 9/Inferno namespace (Sys->FORKNS | Sys->NEWPGRP)
#   2. Checks for cancellation on cancelch
#   3. Dispatches the requested Fog tool
#
toolworker(idjson: string, params: ref JVal, cancelch: chan of int, donech: chan of ref WorkerDone)
{
	# Isolate namespace and process group immediately
	sys->pctl(Sys->FORKNS | Sys->NEWPGRP, nil);

	name := getstr(params, "name");
	args := getfield(params, "arguments");
	if(name == nil) {
		donech <-= ref WorkerDone(idjson, mkerror(idjson, ERR_INVALID_PARAMS, "missing tool name", nil));
		return;
	}
	donech <-= ref WorkerDone(idjson, awaittool(idjson, name, args, cancelch));
}

runtool(name: string, args: ref JVal, workch: chan of string, pidch: chan of int)
{
	# Its own process group, so a cancel can kill it and whatever it started.
	pidch <-= sys->pctl(Sys->NEWPGRP, nil);
	case name {
	"fog_rc" =>
		script := getstr(args, "script");
		scratch := getstr(args, "scratch_label");
		if(script == nil) {
			workch <-= toolerror("missing required argument: script");
			return;
		}
		(ok, out) := execrcsandbox(script, scratch);
		if(ok)
			workch <-= toolok(out, "{\"scratch\":" + jstropt(scratch) + "}");
		else
			workch <-= toolerror(out);

	"fog_ns_check" =>
		root := getstr(args, "root");
		rel := getstr(args, "path");
		if(root == nil || rel == nil) {
			workch <-= toolerror("missing required arguments: root, path");
			return;
		}
		if(root == "" || root[0] != '/' || badname(root) || badname(rel)) {
			workch <-= toolerror("root must be an absolute path; names must hold no control characters");
			return;
		}
		confined := resolveconfined(root, rel);
		workch <-= toolok(confined, "{\"root\":" + jstr(root) + ",\"resolved\":" + jstr(confined) + "}");

	"fog_gefs_snap" =>
		op := getstr(args, "op");
		label := getstr(args, "label");
		target := getstr(args, "target");
		if(op == nil || label == nil) {
			workch <-= toolerror("missing required arguments: op, label");
			return;
		}
		if(op != "fork" && op != "commit" && op != "delete") {
			workch <-= toolerror("op must be fork, commit or delete");
			return;
		}
		(ok, msg) := gefsctl(op, label, target);
		if(ok)
			workch <-= toolok(msg, "{\"op\":" + jstr(op) + ",\"label\":" + jstr(label) + "}");
		else
			workch <-= toolerror(msg);

	"fog_ns_mount" =>
		src := getstr(args, "source");
		mtpt := getstr(args, "mountpoint");
		mode := getstr(args, "mode");
		aname := getstr(args, "aname");
		if(src == nil || mtpt == nil) {
			workch <-= toolerror("missing required arguments: source, mountpoint");
			return;
		}
		(ok, msg) := mountappns(src, mtpt, mode, aname);
		if(ok)
			workch <-= toolok(msg, "{\"source\":" + jstr(src) + ",\"mountpoint\":" + jstr(mtpt) + "}");
		else
			workch <-= toolerror(msg);

	* =>
		workch <-= toolerror("unknown tool: " + name);
	}
}

resourceworker(idjson: string, params: ref JVal, cancelch: chan of int, donech: chan of ref WorkerDone)
{
	pid := sys->pctl(Sys->FORKNS | Sys->NEWPGRP, nil);
	uri := getstr(params, "uri");
	if(uri == nil) {
		donech <-= ref WorkerDone(idjson, mkerror(idjson, ERR_INVALID_PARAMS, "missing uri", nil));
		return;
	}
	if(cancelled(cancelch)) {
		donech <-= ref WorkerDone(idjson, nil);
		return;
	}
	if(uri == "fog://namespace/mounts") {
		# This worker's own namespace (a copy of the server's), not another process's.
		(ok, data) := readfile("/prog/" + string pid + "/ns", 65536);
		if(!ok)
			(ok, data) = readfile("/proc/" + string pid + "/ns", 65536);
		if(!ok)
			data = "namespace view unavailable";
		res := "{\"contents\":[{\"uri\":" + jstr(uri) + ",\"mimeType\":\"text/plain\",\"text\":" + jstr(data) + "}]}";
		donech <-= ref WorkerDone(idjson, mkresult(idjson, res));
	} else {
		donech <-= ref WorkerDone(idjson, mkerror(idjson, ERR_INVALID_PARAMS, "unknown resource: " + uri, nil));
	}
}

#
# Fog integration helpers (9P file operations in the forked namespace)
#

execrcsandbox(script: string, scratch: string): (int, string)
{
	# If a gefs scratchpad label is provided, request a CoW fork/mount via /srv/gefs.ctl if present
	if(scratch != nil && scratch != "") {
		(ok, msg) := gefsctl("fork", "base", scratch);
		if(!ok)
			return (0, "gefs scratchpad setup failed: " + msg);
	}
	for(i := 0; i < len script; i++)
		if(script[i] == 0)
			return (0, "script holds a NUL");

	rc := load Command RC_PATH;
	if(rc == nil)
		return (0, sys->sprint("rc not run: cannot load %s: %r", RC_PATH));

	p := array[2] of ref Sys->FD;
	if(sys->pipe(p) < 0)
		return (0, sys->sprint("pipe failed: %r"));

	# The script is rc's -c argument: no file to share or race on, nothing left behind.
	# rc gets the write end by number in an fd group of its own; only once it has that group
	# does this proc drop its copy, so the read below sees EOF when rc and its children are done.
	statusch := chan[1] of string;
	readych := chan of int;
	spawn rcproc(rc, script, p[1].fd, readych, statusch);
	<-readych;
	p[1] = nil;

	out := array[MAX_OUTPUT] of byte;
	buf := array[8192] of byte;
	n := 0;
	truncated := 0;
	while((r := sys->read(p[0], buf, len buf)) > 0) {
		if(n + r > len out) {
			r = len out - n;
			truncated = 1;
		}
		out[n:] = buf[0:r];
		n += r;
	}
	# rcproc reports an exception before it exits, so before the last write end closes; a
	# command that ends by exit(2) reports nothing. Either way, at EOF the status is decided.
	status: string;
	alt {
	st := <-statusch =>
		status = st;
	* =>
		status = nil;
	}
	text := string out[0:n];
	while(len text > 0 && text[len text - 1] == '\n')
		text = text[0:len text - 1];
	if(truncated)
		text += "\n[output truncated]";
	if(status != nil)
		return (0, text + "\n[" + status + "]");
	return (1, text);
}

rcproc(rc: Command, script: string, wfd: int, readych: chan of int, statusch: chan of string)
{
	sys->pctl(Sys->NEWFD, wfd :: nil);
	readych <-= 1;
	null := sys->open("/dev/null", Sys->OREAD);
	if(null != nil)
		sys->dup(null.fd, 0);
	null = nil;
	sys->dup(wfd, 1);
	sys->dup(wfd, 2);
	if(wfd > 2)
		sys->fildes(wfd);	# the FD it makes closes wfd when dropped
	{
		rc->init(nil, "rc" :: "-c" :: script :: nil);
	} exception e {
	"*" =>
		statusch <-= e;
		return;
	}
	statusch <-= nil;
}

# A gefs ctl command is one line: every word of it is a plain token, so none can add another.
gefsctl(op: string, label: string, target: string): (int, string)
{
	if(!plaintoken(op) || !plaintoken(label) || (target != nil && target != "" && !plaintoken(target)))
		return (0, "gefs op, label and target must be 1-64 of [A-Za-z0-9._-]");

	fd := sys->open("/srv/gefs.ctl", Sys->OWRITE);
	if(fd == nil)
		return (0, sys->sprint("/srv/gefs.ctl unavailable: %r"));

	cmd := op + " " + label;
	if(target != nil && target != "")
		cmd += " " + target;
	cmd += "\n";

	b := array of byte cmd;
	if(sys->write(fd, b, len b) != len b)
		return (0, sys->sprint("gefsctl write failed: %r"));
	return (1, "ok: " + cmd);
}

plaintoken(s: string): int
{
	if(s == nil || len s > MAX_TOKEN)
		return 0;
	for(i := 0; i < len s; i++) {
		c := s[i];
		if(!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-'))
			return 0;
	}
	return 1;
}

# A name for the namespace holds no control character (NUL above all).
badname(s: string): int
{
	for(i := 0; i < len s; i++)
		if(s[i] < ' ' || s[i] == 16r7f)
			return 1;
	return 0;
}

# Mount another application's 9P namespace (via /srv/..., net!host!port dial, or local bind)
# at an absolute mountpoint under /n or /work, confined there, inside the caller's FORKNS namespace.
mountappns(src: string, mtpt: string, mode: string, aname: string): (int, string)
{
	if(badname(src) || badname(mtpt) || (aname != nil && badname(aname)))
		return (0, "source, mountpoint and aname must hold no control characters");
	(nil, segs) := sys->tokenize(mtpt, "/");
	if(mtpt == "" || mtpt[0] != '/' || segs == nil || (hd segs != "n" && hd segs != "work"))
		return (0, "mountpoint must be an absolute path under /n or /work");
	rest := "";
	for(l := tl segs; l != nil; l = tl l)
		rest += "/" + hd l;
	confined := resolveconfined("/" + hd segs, rest);

	flags: int;
	case mode {
	"" or "replace" => flags = Sys->MREPL;
	"before" => flags = Sys->MBEFORE;
	"after" => flags = Sys->MAFTER;
	"create" => flags = Sys->MREPL | Sys->MCREATE;
	* => return (0, "mode must be replace, before, after or create");
	}

	if(len src >= 5 && src[0:5] == "/srv/") {
		fd := sys->open(src, Sys->ORDWR);
		if(fd == nil)
			return (0, sys->sprint("open %s failed: %r", src));
		if(sys->mount(fd, nil, confined, flags, aname) < 0)
			return (0, sys->sprint("mount %s -> %s failed: %r", src, confined));
		return (1, "mounted " + src + " at " + confined);
	}

	if(len src >= 4 && src[0:4] == "net!") {
		(ok, conn) := sys->dial(src, nil);
		if(ok < 0 || conn.dfd == nil)
			return (0, sys->sprint("dial %s failed: %r", src));
		if(sys->mount(conn.dfd, nil, confined, flags, aname) < 0)
			return (0, sys->sprint("mount %s -> %s failed: %r", src, confined));
		return (1, "mounted " + src + " at " + confined);
	}

	if(sys->bind(src, confined, flags) < 0)
		return (0, sys->sprint("bind %s -> %s failed: %r", src, confined));
	return (1, "bound " + src + " at " + confined);
}

# Mirrors FogSecurity.dfy ResolveConfined: clamps '..' traversal at root
resolveconfined(root: string, rel: string): string
{
	(nil, rootSegs) := sys->tokenize(root, "/");
	(nil, relSegs) := sys->tokenize(rel, "/");

	acc := list2arr(rootSegs);
	rootLen := len acc;
	curLen := rootLen;

	for(; relSegs != nil; relSegs = tl relSegs) {
		seg := hd relSegs;
		if(seg == "" || seg == ".")
			continue;
		if(seg == "..") {
			if(curLen > rootLen)
				curLen--;
		} else {
			if(curLen == len acc) {
				next := array[len acc + 8] of string;
				next[0:] = acc;
				acc = next;
			}
			acc[curLen++] = seg;
		}
	}

	out := "";
	for(i := 0; i < curLen; i++)
		out += "/" + acc[i];
	if(out == "")
		return "/";
	return out;
}

list2arr(l: list of string): array of string
{
	n := 0;
	for(p := l; p != nil; p = tl p)
		n++;
	a := array[n] of string;
	i := 0;
	for(p = l; p != nil; p = tl p)
		a[i++] = hd p;
	return a;
}

readfile(path: string, limit: int): (int, string)
{
	fd := sys->open(path, Sys->OREAD);
	if(fd == nil)
		return (0, nil);
	buf := array[limit] of byte;
	n := 0;
	while(n < limit && (r := sys->read(fd, buf[n:], limit - n)) > 0)
		n += r;
	if(n == 0)
		return (0, nil);
	return (1, string buf[0:n]);
}

#
# MCP 2026-07-28 & 2025-11-25 JSON payloads
#

issupportedversion(v: string): int
{
	return v == PROTOCOL_LATEST || v == PROTOCOL_LEGACY;
}

discoverjson(): string
{
	return "{" +
		"\"protocolVersions\":[\"" + PROTOCOL_LATEST + "\",\"" + PROTOCOL_LEGACY + "\"]," +
		"\"serverInfo\":{\"name\":\"fog-mcp\",\"version\":\"0.1.0\"}," +
		"\"capabilities\":{\"tools\":{\"listChanged\":false},\"resources\":{\"listChanged\":false}}" +
	"}";
}

initializejson(reqver: string): string
{
	ver := PROTOCOL_LEGACY;
	if(reqver == PROTOCOL_LATEST)
		ver = PROTOCOL_LATEST;
	return "{" +
		"\"protocolVersion\":\"" + ver + "\"," +
		"\"serverInfo\":{\"name\":\"fog-mcp\",\"version\":\"0.1.0\"}," +
		"\"capabilities\":{\"tools\":{\"listChanged\":false},\"resources\":{\"listChanged\":false}}" +
	"}";
}

toolslistjson(): string
{
	return "{\"tools\":[" +
		"{\"name\":\"fog_rc\",\"description\":\"Execute an rc script inside an isolated Plan 9/Fog namespace (FORKNS) with an optional gefs CoW scratchpad and session_id.\",\"inputSchema\":{\"type\":\"object\",\"properties\":{\"script\":{\"type\":\"string\"},\"scratch_label\":{\"type\":\"string\"},\"session_id\":{\"type\":\"string\"}},\"required\":[\"script\"]}}," +
		"{\"name\":\"fog_ns_mount\",\"description\":\"Mount another application's 9P namespace (/srv/..., net!host!port, or local path) into a confined /n or /work mountpoint.\",\"inputSchema\":{\"type\":\"object\",\"properties\":{\"source\":{\"type\":\"string\"},\"mountpoint\":{\"type\":\"string\"},\"mode\":{\"type\":\"string\",\"enum\":[\"replace\",\"before\",\"after\",\"create\"]},\"aname\":{\"type\":\"string\"},\"session_id\":{\"type\":\"string\"}},\"required\":[\"source\",\"mountpoint\"]}}," +
		"{\"name\":\"fog_ns_check\",\"description\":\"Resolve a relative path confined to a namespace root (clamping .. traversal).\",\"inputSchema\":{\"type\":\"object\",\"properties\":{\"root\":{\"type\":\"string\"},\"path\":{\"type\":\"string\"}},\"required\":[\"root\",\"path\"]}}," +
		"{\"name\":\"fog_gefs_snap\",\"description\":\"Fork, commit, or delete a gefs copy-on-write snapshot via /srv/gefs.ctl.\",\"inputSchema\":{\"type\":\"object\",\"properties\":{\"op\":{\"type\":\"string\",\"enum\":[\"fork\",\"commit\",\"delete\"]},\"label\":{\"type\":\"string\"},\"target\":{\"type\":\"string\"}},\"required\":[\"op\",\"label\"]}}" +
	"]}";
}

resourceslistjson(): string
{
	return "{\"resources\":[" +
		"{\"uri\":\"fog://namespace/mounts\",\"name\":\"Active Namespace Mounts\",\"mimeType\":\"text/plain\"}" +
	"]}";
}

toolok(text: string, structured: string): string
{
	return "{\"content\":[{\"type\":\"text\",\"text\":" + jstr(text) + "}],\"structuredContent\":" + structured + ",\"isError\":false}";
}

toolerror(msg: string): string
{
	return "{\"content\":[{\"type\":\"text\",\"text\":" + jstr(msg) + "}],\"isError\":true}";
}

mkresult(idjson: string, resultjson: string): string
{
	return "{\"jsonrpc\":\"2.0\",\"id\":" + idjson + ",\"result\":" + resultjson + "}";
}

mkerror(idjson: string, code: int, msg: string, datajson: string): string
{
	e := "{\"code\":" + string code + ",\"message\":" + jstr(msg);
	if(datajson != nil)
		e += ",\"data\":" + datajson;
	e += "}";
	return "{\"jsonrpc\":\"2.0\",\"id\":" + idjson + ",\"error\":" + e + "}";
}

#
# Active request tracking & cancellation
#

cancelactive(active: list of ref ActiveReq, id: string)
{
	for(l := active; l != nil; l = tl l)
		if((hd l).id == id) {
			cancel((hd l).cancel);
			return;
		}
}

findactive(active: list of ref ActiveReq, id: string): int
{
	for(l := active; l != nil; l = tl l)
		if((hd l).id == id)
			return 1;
	return 0;
}

removeactive(active: list of ref ActiveReq, id: string): list of ref ActiveReq
{
	if(active == nil)
		return nil;
	h := hd active;
	if(h.id == id)
		return tl active;
	return h :: removeactive(tl active, id);
}

#
# Self-contained JSON parser & serializer (zero external JSON module dependencies)
#

getfield(v: ref JVal, key: string): ref JVal
{
	if(v == nil)
		return nil;
	pick o := v {
	Obj =>
		for(l := o.k; l != nil; l = tl l) {
			(k, val) := hd l;
			if(k == key)
				return val;
		}
	}
	return nil;
}

getstr(v: ref JVal, key: string): string
{
	f := getfield(v, key);
	if(f == nil)
		return nil;
	pick s := f {
	Str =>
		return s.s;
	}
	return nil;
}

getmetaversion(params: ref JVal): string
{
	meta := getfield(params, "_meta");
	if(meta == nil)
		return nil;
	return getstr(meta, "io.modelcontextprotocol/protocolVersion");
}

getrawid(v: ref JVal): (int, string)
{
	return getrawidfield(v, "id");
}

getrawidfield(v: ref JVal, key: string): (int, string)
{
	f := getfield(v, key);
	if(f == nil)
		return (0, nil);
	pick x := f {
	Str =>
		return (1, jstr(x.s));
	Num =>
		return (1, x.s);
	Null =>
		return (1, "null");
	}
	return (0, nil);
}

jstropt(s: string): string
{
	if(s == nil)
		return "null";
	return jstr(s);
}

jstr(s: string): string
{
	if(s == nil)
		return "\"\"";
	out := "\"";
	for(i := 0; i < len s; i++) {
		c := s[i];
		case c {
		'"' => out += "\\\"";
		'\\' => out += "\\\\";
		'\n' => out += "\\n";
		'\r' => out += "\\r";
		'\t' => out += "\\t";
		* =>
			if(c < ' ')
				out += sys->sprint("\\u%04x", c);
			else
				out[len out] = c;
		}
	}
	out += "\"";
	return out;
}

trimcrlf(s: string): string
{
	n := len s;
	while(n > 0 && (s[n-1] == '\n' || s[n-1] == '\r'))
		n--;
	return s[0:n];
}

parsejson(s: string): (ref JVal, string)
{
	(v, pos, err) := parseval(s, 0, 0);
	if(err != nil)
		return (nil, err);
	pos = skipws(s, pos);
	if(pos != len s)
		return (nil, "trailing characters");
	return (v, nil);
}

skipws(s: string, i: int): int
{
	while(i < len s) {
		c := s[i];
		if(c != ' ' && c != '\t' && c != '\n' && c != '\r')
			break;
		i++;
	}
	return i;
}

parseval(s: string, i: int, depth: int): (ref JVal, int, string)
{
	i = skipws(s, i);
	if(i >= len s)
		return (nil, i, "unexpected eof");
	c := s[i];
	if(c == '{' || c == '[') {
		if(depth >= MAX_DEPTH)
			return (nil, i, "nested too deeply");
		if(c == '{')
			return parseobj(s, i + 1, depth + 1);
		return parsearr(s, i + 1, depth + 1);
	}
	if(c == '"') {
		(st, next, err) := parsestr(s, i + 1);
		if(err != nil)
			return (nil, next, err);
		return (ref JVal.Str(st), next, nil);
	}
	if(c == 't' && i + 4 <= len s && s[i:i+4] == "true")
		return (ref JVal.Bool(1), i + 4, nil);
	if(c == 'f' && i + 5 <= len s && s[i:i+5] == "false")
		return (ref JVal.Bool(0), i + 5, nil);
	if(c == 'n' && i + 4 <= len s && s[i:i+4] == "null")
		return (ref JVal.Null, i + 4, nil);
	if(c == '-' || (c >= '0' && c <= '9'))
		return parsenum(s, i);
	return (nil, i, "unexpected token");
}

parseobj(s: string, i: int, depth: int): (ref JVal, int, string)
{
	i = skipws(s, i);
	if(i < len s && s[i] == '}')
		return (ref JVal.Obj(nil), i + 1, nil);
	pairs: list of (string, ref JVal);
	for(;;) {
		i = skipws(s, i);
		if(i >= len s || s[i] != '"')
			return (nil, i, "expected string key");
		(key, next, err) := parsestr(s, i + 1);
		if(err != nil)
			return (nil, next, err);
		i = skipws(s, next);
		if(i >= len s || s[i] != ':')
			return (nil, i, "expected ':'");
		(val, vnext, verr) := parseval(s, i + 1, depth);
		if(verr != nil)
			return (nil, vnext, verr);
		pairs = (key, val) :: pairs;
		i = skipws(s, vnext);
		if(i >= len s)
			return (nil, i, "unterminated object");
		if(s[i] == '}')
			return (ref JVal.Obj(revpairs(pairs)), i + 1, nil);
		if(s[i] != ',')
			return (nil, i, "expected ',' or '}'");
		i++;
	}
}

parsearr(s: string, i: int, depth: int): (ref JVal, int, string)
{
	i = skipws(s, i);
	if(i < len s && s[i] == ']')
		return (ref JVal.Arr(array[0] of ref JVal), i + 1, nil);
	items: list of ref JVal;
	n := 0;
	for(;;) {
		(val, next, err) := parseval(s, i, depth);
		if(err != nil)
			return (nil, next, err);
		items = val :: items;
		n++;
		i = skipws(s, next);
		if(i >= len s)
			return (nil, i, "unterminated array");
		if(s[i] == ']') {
			arr := array[n] of ref JVal;
			k := n - 1;
			for(p := items; p != nil; p = tl p)
				arr[k--] = hd p;
			return (ref JVal.Arr(arr), i + 1, nil);
		}
		if(s[i] != ',')
			return (nil, i, "expected ',' or ']'");
		i++;
	}
}

# RFC 8259 strings: no raw control characters, only the defined escapes, \u with surrogate pairs.
parsestr(s: string, i: int): (string, int, string)
{
	out := "";
	while(i < len s) {
		c := s[i++];
		if(c == '"')
			return (out, i, nil);
		if(c < ' ')
			return (nil, i, "control character in string");
		if(c != '\\') {
			out[len out] = c;
			continue;
		}
		if(i >= len s)
			return (nil, i, "unterminated escape");
		e := s[i++];
		case e {
		'"' => out[len out] = '"';
		'\\' => out[len out] = '\\';
		'/' => out[len out] = '/';
		'n' => out[len out] = '\n';
		'r' => out[len out] = '\r';
		't' => out[len out] = '\t';
		'b' => out[len out] = '\b';
		'f' => out[len out] = '\f';
		'u' =>
			(u, next) := hex4(s, i);
			if(u < 0)
				return (nil, i, "invalid \\u escape");
			i = next;
			if(u >= 16rD800 && u <= 16rDBFF) {
				lo := -1;
				if(i + 1 < len s && s[i] == '\\' && s[i+1] == 'u')
					(lo, next) = hex4(s, i + 2);
				if(lo < 16rDC00 || lo > 16rDFFF)
					return (nil, i, "unpaired surrogate");
				i = next;
				u = 16r10000 + ((u - 16rD800) << 10) + (lo - 16rDC00);
			} else if(u >= 16rDC00 && u <= 16rDFFF)
				return (nil, i, "unpaired surrogate");
			out[len out] = u;
		* =>
			return (nil, i, "invalid escape");
		}
	}
	return (nil, i, "unterminated string");
}

hex4(s: string, i: int): (int, int)
{
	if(i + 4 > len s)
		return (-1, i);
	v := 0;
	for(k := i; k < i + 4; k++) {
		c := s[k];
		d: int;
		if(c >= '0' && c <= '9')
			d = c - '0';
		else if(c >= 'a' && c <= 'f')
			d = c - 'a' + 10;
		else if(c >= 'A' && c <= 'F')
			d = c - 'A' + 10;
		else
			return (-1, i);
		v = v * 16 + d;
	}
	return (v, i + 4);
}

# RFC 8259 numbers: -?(0|[1-9][0-9]*)(.[0-9]+)?([eE][+-]?[0-9]+)? -- an id is echoed as written,
# so only a well-formed number may be.
parsenum(s: string, i: int): (ref JVal, int, string)
{
	start := i;
	if(i < len s && s[i] == '-')
		i++;
	if(i < len s && s[i] == '0')
		i++;
	else if(i < len s && s[i] >= '1' && s[i] <= '9')
		i = digits(s, i);
	else
		return (nil, i, "invalid number");
	if(i < len s && s[i] == '.') {
		j := digits(s, i + 1);
		if(j == i + 1)
			return (nil, j, "invalid number");
		i = j;
	}
	if(i < len s && (s[i] == 'e' || s[i] == 'E')) {
		i++;
		if(i < len s && (s[i] == '+' || s[i] == '-'))
			i++;
		j := digits(s, i);
		if(j == i)
			return (nil, j, "invalid number");
		i = j;
	}
	if(i < len s && ((s[i] >= '0' && s[i] <= '9') || s[i] == '.' || s[i] == '-' || s[i] == '+' || s[i] == 'e' || s[i] == 'E'))
		return (nil, i, "invalid number");
	return (ref JVal.Num(s[start:i]), i, nil);
}

digits(s: string, i: int): int
{
	while(i < len s && s[i] >= '0' && s[i] <= '9')
		i++;
	return i;
}

revpairs(l: list of (string, ref JVal)): list of (string, ref JVal)
{
	r: list of (string, ref JVal);
	for(; l != nil; l = tl l)
		r = hd l :: r;
	return r;
}
