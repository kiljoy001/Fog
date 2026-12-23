implement Sysnewfd;

# FOG_DIS_10: a Prog holding descriptors 0, 1, 2 and 5 calls pctl(NEWFD, 1 :: 5 :: nil) and holds
# 1 and 5 only.
include "sys.m";
	sys: Sys;
include "draw.m";

Sysnewfd: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	fd := sys->open("/dev/null", Sys->OREAD);
	sys->dup(fd.fd, 5);
	# Dropped, and closed once the VM collects, as it does before the sleep's wait; Inferno
	# closes it at once.
	fd = nil;
	sys->sleep(50);
	held("before");
	sys->pctl(Sys->NEWFD, 1 :: 5 :: nil);
	held("after");
}

# The descriptors below 7 held, each looked at by a dup onto 7, which makes no ref FD for the heap
# to let go of later.
held(when: string)
{
	s := when;
	for(i := 0; i < 7; i++)
		if(sys->dup(i, 7) == 7)
			s += " " + string i;
	sys->print("%s\n", s);
}
