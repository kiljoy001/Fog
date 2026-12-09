implement SysVersion;

include "sys.m";
	sys: Sys;

include "draw.m";

SysVersion: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_31: fversion is bound to a failing stub until a later slice; it never
# succeeds silently.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	f := sys->fildes(1);
	(msize, vers) := sys->fversion(f, 8192, "9P2000");
	sys->print("fversion %d %d: %r\n", msize, vers == nil);
}
