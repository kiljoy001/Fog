implement Syskill;

# FOG_DIS_14: one Prog parked on a pipe read in a descriptor group of its own, one in a loop,
# until the process is killed.
include "sys.m";
	sys: Sys;
include "draw.m";

Syskill: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	p := array[2] of ref Sys->FD;
	sys->pipe(p);
	sync := chan of int;
	spawn reader(p[0], sync);
	<-sync;
	sys->sleep(100);
	sys->print("ready\n");
	for(;;)
		;
}

reader(fd: ref Sys->FD, sync: chan of int)
{
	sys->pctl(Sys->FORKFD, nil);
	sync <-= 1;
	buf := array[1] of byte;
	sys->read(fd, buf, len buf);
	sys->print("never\n");
}
