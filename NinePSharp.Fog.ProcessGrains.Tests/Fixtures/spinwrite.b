implement SpinWrite;

include "sys.m";
include "draw.m";

SpinWrite: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Appends one byte to /tmp/once, then spins. A second execution would make the
# file two bytes long, so a restart after silo death is visible.
init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	f := sys->open("/tmp/once", Sys->OWRITE);
	if (f == nil)
		f = sys->create("/tmp/once", Sys->OWRITE, 8r666);
	if (f != nil) {
		sys->seek(f, big 0, Sys->SEEKEND);
		sys->write(f, array of byte "x", 1);
	}

	for (;;) {
	}
}
