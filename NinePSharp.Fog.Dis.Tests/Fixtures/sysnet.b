implement Sysnet;

# Slice 5: announce on tcp!127.0.0.1!port, a Prog that listens and echoes one line of the call
# it accepts, a dial that says one and reads it back, a second dial from a local port the
# listening Prog finds as its call's remote, and a dial to a port nothing announces. The
# listening Prog's lines are printed by the first, so the lines come in one order.
include "sys.m";
	sys: Sys;
include "draw.m";

Sysnet: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, argv: list of string)
{
	sys = load Sys Sys->PATH;
	port := hd tl argv;
	closed := hd tl tl argv;
	local := hd tl tl tl argv;
	(ok, c) := sys->announce("tcp!127.0.0.1!" + port);
	sys->print("announce %d ctl %d data %d dir %d\n", ok, c.cfd != nil, c.dfd != nil, prefix(c.dir));
	if(ok < 0)
		return;
	done := chan of string;
	spawn server(c, local, done);
	(dok, d) := sys->dial("tcp!127.0.0.1!" + port, nil);
	sys->print("dial %d ctl %d data %d dir %d\n", dok, d.cfd != nil, d.dfd != nil, prefix(d.dir));
	if(dok < 0)
		return;
	sys->fprint(d.dfd, "hello\n");
	buf := array[64] of byte;
	n := sys->read(d.dfd, buf, len buf);
	sys->print("%s", <-done);
	sys->print("dialer read %s", string buf[0:n]);
	(lok, nil) := sys->dial("tcp!127.0.0.1!" + port, local);
	sys->print("local dial %d\n", lok);
	sys->print("%s", <-done);
	(rok, r) := sys->dial("tcp!127.0.0.1!" + closed, nil);
	sys->print("refused %d ctl %d data %d\n", rok, r.cfd != nil, r.dfd != nil);
}

server(c: Sys->Connection, local: string, done: chan of string)
{
	(ok, l) := sys->listen(c);
	said := sys->sprint("listen %d ctl %d data %d dir %d\n", ok, l.cfd != nil, l.dfd != nil, prefix(l.dir));
	data := sys->open(l.dir + "/data", Sys->ORDWR);
	buf := array[64] of byte;
	n := sys->read(data, buf, len buf);
	sys->fprint(data, "echo %s", string buf[0:n]);
	done <-= said;
	(nil, l) = sys->listen(c);
	remote := sys->open(l.dir + "/remote", Sys->OREAD);
	n = sys->read(remote, buf, len buf);
	done <-= sys->sprint("remote from local %d\n", string buf[0:n] == "127.0.0.1!" + local + "\n");
}

prefix(dir: string): int
{
	return len dir > len "/net/tcp/" && dir[0:len "/net/tcp/"] == "/net/tcp/";
}
