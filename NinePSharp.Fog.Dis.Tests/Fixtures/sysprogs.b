implement Sysprogs;

# FOG_DIS_11: a Dis program spawns three Progs; each pctl gives the Prog's own id. Each then waits
# on a pipe whose writer the program holds, until the program is killed.
include "sys.m";
	sys: Sys;
include "draw.m";

Sysprogs: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	p := array[2] of ref Sys->FD;
	sys->pipe(p);
	ids := chan of int;
	for(i := 0; i < 3; i++)
		spawn prog(ids, p[0]);
	sys->print("%d\n", sys->pctl(0, nil));
	for(i = 0; i < 3; i++)
		sys->print("%d\n", <-ids);
	hold(p[0]);
}

prog(ids: chan of int, fd: ref Sys->FD)
{
	ids <-= sys->pctl(0, nil);
	hold(fd);
}

hold(fd: ref Sys->FD)
{
	buf := array[1] of byte;
	sys->read(fd, buf, len buf);
}
