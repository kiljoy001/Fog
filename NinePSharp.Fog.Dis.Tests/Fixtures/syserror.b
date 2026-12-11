implement SysError;

include "sys.m";
	sys: Sys;

include "draw.m";

SysError: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_06: a failing Sys call sets the Prog's error string, which %r formats with
# the kernel's own text.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	if(sys->open("/does/not/exist", Sys->OREAD) == nil)
		sys->print("%r\n");
}
