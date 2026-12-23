implement SysPark;

include "sys.m";
	sys: Sys;

include "draw.m";

SysPark: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_07: a read that waits parks only the Prog that made it. The writer writes a
# file and prints before the reader can print what it read.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	fds := array[2] of ref Sys->FD;
	if(sys->pipe(fds) < 0) {
		sys->print("pipe: %r\n");
		return;
	}
	spawn reader(fds[1]);
	spawn writer(fds[0]);
}

reader(fd: ref Sys->FD)
{
	buf := array[1] of byte;
	n := sys->read(fd, buf, 1);
	sys->print("read %s\n", string buf);
}

writer(fd: ref Sys->FD)
{
	f := sys->create("/tmp/park", Sys->OWRITE, 8r666);
	if(f == nil) {
		sys->print("create: %r\n");
		return;
	}
	sys->write(f, array of byte "data", 4);
	sys->print("written\n");
	sys->write(fd, array of byte "x", 1);
}
