implement Sysexport;

# export, stream and an MREADONLY bind: a tree served on a pipe and mounted, read through the mount
# with stream, written through it, and bound read-only.
include "sys.m";
	sys: Sys;
include "draw.m";

Sysexport: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

dir(path: string)
{
	fd := sys->create(path, Sys->OREAD, Sys->DMDIR|8r755);
	if(fd == nil)
		sys->print("create %s: %r\n", path);
}

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	dir("/tmp/fogexp");
	dir("/tmp/fogexp/x");
	dir("/tmp/fogexp/m");
	dir("/tmp/fogexp/ro");
	fd := sys->create("/tmp/fogexp/x/f", Sys->OWRITE, 8r644);
	sys->fprint(fd, "exported\n");
	fd = nil;

	p := array[2] of ref Sys->FD;
	sys->pipe(p);
	sys->print("export %d\n", sys->export(p[1], "/tmp/fogexp/x", Sys->EXPASYNC));
	p[1] = nil;
	sys->print("mount %d\n", sys->mount(p[0], nil, "/tmp/fogexp/m", Sys->MREPL|Sys->MCREATE, nil) >= 0);
	p[0] = nil;

	f := sys->open("/tmp/fogexp/m/f", Sys->OREAD);
	sys->print("streamed %d\n", sys->stream(f, sys->fildes(1), 4));
	f = nil;
	w := sys->create("/tmp/fogexp/m/g", Sys->OWRITE, 8r644);
	sys->fprint(w, "made\n");
	w = nil;
	r := sys->open("/tmp/fogexp/x/g", Sys->OREAD);
	buf := array[32] of byte;
	n := sys->read(r, buf, len buf);
	sys->print("through: %s", string buf[0:n]);

	sys->print("bind %d\n", sys->bind("/tmp/fogexp/x", "/tmp/fogexp/ro", Sys->MREPL|Sys->MREADONLY) >= 0);
	if(sys->open("/tmp/fogexp/ro/f", Sys->OWRITE) == nil)
		sys->print("write: %r\n");
	if(sys->open("/tmp/fogexp/ro/f", Sys->OREAD) != nil)
		sys->print("read ok\n");
	if(sys->create("/tmp/fogexp/ro/h", Sys->OWRITE, 8r644) == nil)
		sys->print("create: %r\n");
	if(sys->remove("/tmp/fogexp/ro/g") < 0)
		sys->print("remove: %r\n");
	if(sys->bind("/tmp/fogexp/x", "/tmp/fogexp/m", Sys->MCREATE|Sys->MREADONLY) < 0)
		sys->print("both: %r\n");

	q := array[2] of ref Sys->FD;
	sys->pipe(q);
	if(sys->export(q[1], "/tmp/fogexp/x/f", Sys->EXPASYNC) < 0)
		sys->print("export file: %r\n");
	sys->print("done\n");
}
