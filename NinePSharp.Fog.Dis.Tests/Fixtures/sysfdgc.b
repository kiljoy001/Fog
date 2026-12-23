implement Sysfdgc;

# FOG_DIS_13: a Dis program opens a file and drops every reference to its FD; once the VM has
# collected, as it does before it waits for the kernel, the descriptor is closed.
include "sys.m";
	sys: Sys;
include "draw.m";

Sysfdgc: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	fd := sys->open("/dev/null", Sys->OREAD);
	n := fd.fd;
	sys->print("open %d\n", sys->fildes(n) != nil);
	fd = nil;
	sys->sleep(50);
	sys->print("closed %d\n", sys->fildes(n) == nil);
}
