implement SysNs;

include "sys.m";
	sys: Sys;

include "draw.m";

SysNs: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_27: remove, chdir, fd2path and dup in the process's own namespace and
# descriptor group.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	nilfd: ref Sys->FD;

	sys->create("/tmp/gone", Sys->OWRITE, 8r666);
	sys->print("remove %d\n", sys->remove("/tmp/gone"));
	sys->print("removed %d\n", sys->open("/tmp/gone", Sys->OREAD) == nil);
	sys->print("remove missing %d: %r\n", sys->remove("/does/not/exist"));

	sys->create("/tmp/d", Sys->OREAD, Sys->DMDIR | 8r777);
	x := sys->create("/tmp/d/x", Sys->OWRITE, 8r666);
	sys->write(x, array of byte "data", 4);
	sys->print("chdir %d\n", sys->chdir("/tmp/d"));
	g := sys->open("x", Sys->OREAD);
	buf := array[4] of byte;
	n := sys->read(g, buf, 4);
	sys->print("relative %d %s\n", n, string buf);
	sys->print("chdir missing %d: %r\n", sys->chdir("/does/not/exist"));

	sys->print("fd2path %s\n", sys->fd2path(g));
	sys->print("dup %d\n", sys->dup(g.fd, 7));
	h := sys->fildes(7);
	sys->print("dup read %d\n", sys->read(h, buf, 4));

	g = sys->open("x", Sys->OREAD);
	h = sys->fildes(sys->dup(g.fd, 8));
	n = sys->read(h, buf, 4);
	sys->print("dup data %d %s\n", n, string buf);
	sys->print("fd2path nil %d: %r\n", sys->fd2path(nilfd) == nil);
}
