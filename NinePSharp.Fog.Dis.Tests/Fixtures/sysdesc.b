implement SysDesc;

include "sys.m";
	sys: Sys;

include "draw.m";

SysDesc: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_29: bind, unmount, pipe, werrstr and iounit on the process's namespace and
# descriptors.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	nilfd: ref Sys->FD;

	sys->create("/tmp/a", Sys->OREAD, Sys->DMDIR | 8r777);
	sys->create("/tmp/b", Sys->OREAD, Sys->DMDIR | 8r777);
	x := sys->create("/tmp/b/x", Sys->OWRITE, 8r666);
	sys->write(x, array of byte "bound", 5);
	sys->print("bind %d\n", sys->bind("/tmp/b", "/tmp/a", Sys->MREPL));
	buf := array[5] of byte;
	f := sys->open("/tmp/a/x", Sys->OREAD);
	n := sys->read(f, buf, 5);
	sys->print("bound %d %s\n", n, string buf);
	sys->print("unmount %d\n", sys->unmount("/tmp/b", "/tmp/a"));
	sys->print("unbound %d\n", sys->open("/tmp/a/x", Sys->OREAD) == nil);

	c := sys->create("/tmp/c", Sys->OREAD, Sys->DMDIR | 8r777);
	cx := sys->create("/tmp/c/x", Sys->OWRITE, 8r666);
	sys->write(cx, array of byte "c", 1);
	bx := sys->create("/tmp/b/x", Sys->OWRITE, 8r666);
	sys->write(bx, array of byte "b", 1);
	sys->print("bind b %d\n", sys->bind("/tmp/b", "/tmp/a", Sys->MREPL));
	sys->print("bind c %d\n", sys->bind("/tmp/c", "/tmp/a", Sys->MBEFORE));
	ub := array[1] of byte;
	g := sys->open("/tmp/a/x", Sys->OREAD);
	n = sys->read(g, ub, 1);
	sys->print("union %d %s\n", n, string ub);
	sys->print("named unmount %d\n", sys->unmount("/tmp/c", "/tmp/a"));
	g = sys->open("/tmp/a/x", Sys->OREAD);
	n = sys->read(g, ub, 1);
	sys->print("after named %d %s\n", n, string ub);
	sys->print("unmount all %d\n", sys->unmount("", "/tmp/a"));

	fds := array[2] of ref Sys->FD;
	sys->print("pipe %d %d %d\n", sys->pipe(fds), fds[0] != nil, fds[1] != nil);
	sys->print("pipe write %d\n", sys->write(fds[0], array of byte "y", 1));
	one := array[1] of byte;
	n = sys->read(fds[1], one, 1);
	sys->print("pipe read %d %s\n", n, string one);
	short := array[1] of ref Sys->FD;
	sys->print("pipe short %d\n", sys->pipe(short));

	sys->print("werrstr %d\n", sys->werrstr("custom"));
	sys->print("err %r\n");
	sys->print("werrstr nil %d\n", sys->werrstr(nil));
	sys->print("err nil %r\n");
	sys->print("iounit nil %d: %r\n", sys->iounit(nilfd));
}
