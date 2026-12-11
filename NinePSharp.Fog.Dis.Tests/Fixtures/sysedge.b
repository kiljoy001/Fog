implement SysEdge;

include "sys.m";
	sys: Sys;

include "draw.m";

SysEdge: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_21: slice 1's Sys functions at their edges, as emu's inferno.c has them.
# /tmp/data holds "abcdefgh".
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	out := sys->fildes(1);
	nilfd: ref Sys->FD;
	nilstr: string;
	buf := array[4] of byte;

	# Each failure follows one with another error text, so %r shows each call set its own.
	if(sys->fildes(99) == nil)
		sys->print("fildes nil: %r\n");
	if(sys->open("/does/not/exist", Sys->OREAD) == nil)
		sys->print("open nil: %r\n");
	n := sys->read(nilfd, buf, 4);
	sys->print("read nil fd %d: %r\n", n);
	if(sys->open(nilstr, Sys->OREAD) == nil)
		sys->print("open nil path: %r\n");
	n = sys->read(nilfd, buf, 0);
	sys->print("read nil fd none %d: %r\n", n);
	n = sys->write(nilfd, buf, 4);
	sys->print("write nil fd %d\n", n);
	n = sys->write(nilfd, buf, 0);
	sys->print("write nil fd none %d\n", n);
	n = sys->fprint(nilfd, "x");
	sys->print("fprint nil fd %d\n", n);

	f := sys->open("/tmp/data", Sys->OREAD);
	sys->print("read long %d\n", sys->read(f, buf, 100));
	sys->print("buf %s\n", string buf);
	sys->print("read negative %d\n", sys->read(f, buf, -1));
	sys->print("read nil buf %d\n", sys->read(f, nil, 4));
	sys->print("read slice %d\n", sys->read(f, buf[2:], 4));
	sys->print("buf %s\n", string buf);

	# a failed open or fildes is nil even where the result was an FD before
	f = sys->open("/does/not/exist", Sys->OREAD);
	sys->print("reopen nil %d\n", f == nil);
	out2 := sys->fildes(1);
	out2 = sys->fildes(99);
	sys->print("refildes nil %d\n", out2 == nil);

	sys->print("write negative %d\n", sys->write(out, buf, -1));
	sys->print("write nil buf %d\n", sys->write(out, nil, 4));
	n = sys->write(out, buf[1:3], 100);
	sys->print(" write long %d\n", n);
	n = sys->fprint(out, "%s-%d", "f", 7);
	sys->print(" fprint %d\n", n);
}
