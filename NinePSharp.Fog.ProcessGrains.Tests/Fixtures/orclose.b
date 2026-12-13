implement OrClose;

include "sys.m";
include "draw.m";

OrClose: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	fd := sys->create("/tmp/scratch", Sys->OWRITE | Sys->ORCLOSE, 8r666);
	if (fd == nil) {
		sys->print("create: %r\n");
		return;
	}

	sys->write(fd, array of byte "x", 1);
	buf := array[1] of byte;
	sys->read(sys->fildes(0), buf, 1);
}
