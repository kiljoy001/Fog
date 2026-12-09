implement SysReuse;

include "sys.m";
	sys: Sys;

include "draw.m";

SysReuse: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_34: a call's result goes into the variable it already holds. A failing pipe
# leaves -1 in the variable, so a successful pipe has to write 0 there; a successful stat leaves a
# Dir, so a failing stat has to write zerodir; and fversion's nil string has to replace the "old"
# that keep puts in the same return temp. /tmp/f holds "hello".
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;

	short := array[1] of ref Sys->FD;
	r := sys->pipe(short);
	sys->print("pipe bad %d\n", r);
	fds := array[2] of ref Sys->FD;
	r = sys->pipe(fds);
	sys->print("pipe ok %d\n", r);

	path := "/tmp/f";
	(ok, d) := sys->stat(path);
	sys->print("stat ok %d %d %d\n", ok, int d.length, d.name == nil);
	path = "/does/not/exist";
	(ok, d) = sys->stat(path);
	sys->print("stat bad %d %d %d\n", ok, int d.length, d.name == nil);

	msize := 0;
	vers := "old";
	(msize, vers) = keep(msize, vers);
	(msize, vers) = sys->fversion(sys->fildes(1), 8192, "9P2000");
	sys->print("fversion %d %d: %r\n", msize, vers == nil);
}

keep(m: int, v: string): (int, string)
{
	return (m, v);
}
