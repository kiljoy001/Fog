implement ReadFd3;

include "sys.m";
include "draw.m";

ReadFd3: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	fd := sys->fildes(3);
	if (fd == nil) {
		sys->print("bad fd\n");
		return;
	}

	buf := array[32] of byte;
	n := sys->read(fd, buf, len buf);
	if (n < 0) {
		sys->print("read: %r\n");
		return;
	}

	for (i := 0; i < n; i++)
		sys->print("%c", int buf[i]);
}
