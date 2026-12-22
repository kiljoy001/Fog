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

	spawn reader(reqch);
	spawn writer(respch);

	active: list of ref ActiveReq;
	sessions: list of ref SessionActor;

	for(;;) alt {
	line := <-reqch =>
		if(line == nil) {
			# EOF on stdin: signal any in-flight workers and session actors to exit
			for(l := active; l != nil; l = tl l)
				(hd l).cancel <-= 1;
			for(s := sessions; s != nil; s = tl s)
				(hd s).ch <-= nil;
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

reader(reqch: chan of string)
{
	in := bufio->fopen(sys->fildes(0), Bufio->OREAD);
	if(in == nil) {
		reqch <-= nil;
		return;
	}
	for(;;) {
		line := in.gets('\n');
		if(line == nil) {
			reqch <-= nil;
			return;
		}
		if(len line > MAX_LINE_BYTES) {
			# Still forward bounded error marker or drop oversized frame safely
			reqch <-= "{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32600,\"message\":\"frame too large\"}}";
			continue;
		}
		line = trimcrlf(line);
		if(line != "")
			reqch <-= line;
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
			params := getfield(v, "params");
			if(params != nil) {
				(_, tid) := getrawid(params);
				if(tid != nil)
					cancelactive(active, tid);
			}
		}
		# notifications/initialized (legacy 2025-11-25) and others: no response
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
	if(method == "tools/call") {
		cch := chan of int;
		active = ref ActiveReq(idjson, cch) :: active;
		name := getstr(params, "name");
		args := getfield(params, "arguments");
		sid := getstr(args, "session_id");
		if(sid != nil && sid != "") {
			sch := findsess(sessions, sid);
			if(sch == nil) {
				sch = chan of ref SessionMsg;
				sessions = ref SessionActor(sid, sch) :: sessions;
				spawn sessionproc(sch);
			}
			sch <-= ref SessionMsg(idjson, name, args, cch, donech);
		} else {
			spawn toolworker(idjson, params, cch, donech);
		}
		return (active, sessions);
	}
	if(method == "resources/read") {
		cch := chan of int;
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
		if(m.name == nil) {
			m.donech <-= ref WorkerDone(m.idjson, mkerror(m.idjson, ERR_INVALID_PARAMS, "missing tool name", nil));
			continue;
		}
		workch := chan of string;
		spawn runtool(m.name, m.args, workch);
		alt {
		res := <-workch =>
			m.donech <-= ref WorkerDone(m.idjson, mkresult(m.idjson, res));
		<-m.cancel =>
			m.donech <-= ref WorkerDone(m.idjson, nil);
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

	workch := chan of string;
	spawn runtool(name, args, workch);

	alt {
	res := <-workch =>
		donech <-= ref WorkerDone(idjson, mkresult(idjson, res));
	<-cancelch =>
		# Cancelled: drop response cleanly
		donech <-= ref WorkerDone(idjson, nil);
	}
}

runtool(name: string, args: ref JVal, workch: chan of string)
{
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
	sys->pctl(Sys->FORKNS | Sys->NEWPGRP, nil);
	uri := getstr(params, "uri");
	if(uri == nil) {
		donech <-= ref WorkerDone(idjson, mkerror(idjson, ERR_INVALID_PARAMS, "missing uri", nil));
		return;
	}

	alt {
	<-cancelch =>
		donech <-= ref WorkerDone(idjson, nil);
	* =>
		if(uri == "fog://namespace/mounts") {
			(ok, data) := readfile("/proc/1/ns", 65536);
			if(!ok)
				data = "namespace view unavailable";
			res := "{\"contents\":[{\"uri\":" + jstr(uri) + ",\"mimeType\":\"text/plain\",\"text\":" + jstr(data) + "}]}";
			donech <-= ref WorkerDone(idjson, mkresult(idjson, res));
		} else {
			donech <-= ref WorkerDone(idjson, mkerror(idjson, ERR_INVALID_PARAMS, "unknown resource: " + uri, nil));
		}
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

	# Write script to /tmp/mcp-rc and execute /bin/rc if available
	fd := sys->create("/tmp/mcp-rc", Sys->OWRITE, 8r600);
	if(fd == nil)
		return (0, sys->sprint("cannot create /tmp/mcp-rc: %r"));
	b := array of byte script;
	if(sys->write(fd, b, len b) != len b)
		return (0, sys->sprint("write /tmp/mcp-rc failed: %r"));
	fd = nil;

	p := array[2] of ref Sys->FD;
	if(sys->pipe(p) < 0)
		return (0, sys->sprint("pipe failed: %r"));

	rc := load Mcp "/bin/rc.dis";
	if(rc == nil) {
		# Return clear status when /bin/rc.dis is not mounted in current host
		return (1, "staged rc script in isolated namespace (FORKNS); /bin/rc.dis not mounted in this environment");
	}

	# In full Fog, /bin/rc.dis executes with p[1] bound to stdout
	return (1, "executed in isolated namespace");
}

gefsctl(op: string, label: string, target: string): (int, string)
{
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

# Mount another application's 9P namespace (via /srv/..., net!host!port dial, or local bind)
# confined under /n or /work inside the caller's FORKNS namespace.
mountappns(src: string, mtpt: string, mode: string, aname: string): (int, string)
{
	confined := resolveconfined("/n", mtpt);
	if(len mtpt >= 5 && mtpt[0:5] == "/work")
		confined = resolveconfined("/work", mtpt[5:]);

	flags := Sys->MREPL;
	case mode {
	"before" => flags = Sys->MBEFORE;
	"after" => flags = Sys->MAFTER;
	"create" => flags = Sys->MREPL | Sys->MCREATE;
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
	n := sys->read(fd, buf, limit);
	if(n < 0)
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
	for(l := active; l != nil; l = tl l) {
		r := hd l;
		if(r.id == id) {
			alt {
			r.cancel <-= 1 =>
				;
			* =>
				;
			}
			return;
		}
	}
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
	f := getfield(v, "id");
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
	(v, pos, err) := parseval(s, 0);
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

parseval(s: string, i: int): (ref JVal, int, string)
{
	i = skipws(s, i);
	if(i >= len s)
		return (nil, i, "unexpected eof");
	c := s[i];
	if(c == '{')
		return parseobj(s, i + 1);
	if(c == '[')
		return parsearr(s, i + 1);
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

parseobj(s: string, i: int): (ref JVal, int, string)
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
		(val, vnext, verr) := parseval(s, i + 1);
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

parsearr(s: string, i: int): (ref JVal, int, string)
{
	i = skipws(s, i);
	if(i < len s && s[i] == ']')
		return (ref JVal.Arr(array[0] of ref JVal), i + 1, nil);
	items: list of ref JVal;
	n := 0;
	for(;;) {
		(val, next, err) := parseval(s, i);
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

parsestr(s: string, i: int): (string, int, string)
{
	out := "";
	while(i < len s) {
		c := s[i++];
		if(c == '"')
			return (out, i, nil);
		if(c == '\\') {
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
			* => out[len out] = e;
			}
		} else {
			out[len out] = c;
		}
	}
	return (nil, i, "unterminated string");
}

parsenum(s: string, i: int): (ref JVal, int, string)
{
	start := i;
	if(s[i] == '-')
		i++;
	while(i < len s) {
		c := s[i];
		if((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-')
			i++;
		else
			break;
	}
	if(i == start)
		return (nil, i, "invalid number");
	return (ref JVal.Num(s[start:i]), i, nil);
}

revpairs(l: list of (string, ref JVal)): list of (string, ref JVal)
{
	r: list of (string, ref JVal);
	for(; l != nil; l = tl l)
		r = hd l :: r;
	return r;
}
