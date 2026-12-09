implement SysReadN;

include "sys.m";
	sys: Sys;

include "draw.m";

SysReadN: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_32: readn returns the bytes it read before a later read fails, with the
# kernel's error. The server gives two bytes at a time and refuses the second read of "slow".
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	c := sys->fildes(3);
	c2 := sys->fildes(3);
	sys->print("mount nil old %d: %r\n", sys->mount(c2, nil, nil, Sys->MREPL, nil));
	sys->print("mount %d\n", sys->mount(c, nil, "/n", Sys->MREPL, nil));
	f := sys->open("/n/slow", Sys->OREAD);
	b := array[4] of byte;
	n := sys->readn(f, b, 4);
	sys->print("readn %d: %r\n", n);
}
