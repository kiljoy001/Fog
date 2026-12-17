implement SysLoad;

include "sys.m";
	sys: Sys;

include "draw.m";

Greet: module
{
	greet: fn(): string;
};

SysLoad: module
{
	init: fn(nil: ref Draw->Context, argv: list of string);
};

# Dis.feature FOG_DIS_35: load reads modules through the process's namespace, sees its binds and
# unmounts, needs read permission only, and never reads the silo host's disk, whose path for
# greet's fixture is the one argument.
init(nil: ref Draw->Context, argv: list of string)
{
	sys = load Sys Sys->PATH;
	host := hd tl argv;

	try("namespace", "/tmp/greet.dis");

	sys->create("/tmp/a", Sys->OREAD, Sys->DMDIR | 8r777);
	sys->create("/tmp/b", Sys->OREAD, Sys->DMDIR | 8r777);
	copy("/tmp/greet.dis", "/tmp/a/greet.dis", 8r644);
	sys->bind("/tmp/a", "/tmp/b", Sys->MREPL);
	try("bound", "/tmp/b/greet.dis");
	sys->unmount(nil, "/tmp/b");
	try("unbound", "/tmp/b/greet.dis");

	copy("/tmp/greet.dis", "/tmp/ro.dis", 8r444);
	try("readonly", "/tmp/ro.dis");
	copy("/tmp/greet.dis", "/tmp/wo.dis", 8r222);
	try("writeonly", "/tmp/wo.dis");

	try("missing", "/dis/lib/none.dis");
	try("builtin", "$Greet");
	try("host", host);
}

try(name, path: string)
{
	g := load Greet path;
	if(g == nil)
		sys->print("%s nil: %r\n", name);
	else
		sys->print("%s %s\n", name, g->greet());
}

copy(from, dest: string, perm: int)
{
	f := sys->open(from, Sys->OREAD);
	buf := array[8192] of byte;
	n := sys->read(f, buf, len buf);
	t := sys->create(dest, Sys->OWRITE, perm);
	sys->write(t, buf, n);
}
