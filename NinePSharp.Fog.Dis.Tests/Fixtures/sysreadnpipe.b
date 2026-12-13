implement SysReadNPipe;

include "sys.m";
	sys: Sys;

include "draw.m";

SysReadNPipe: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_33: readn asks only for what is left of its count after a short read. The
# writer gives two bytes, waits, then four more; readn has room for four.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	fds := array[2] of ref Sys->FD;
	if(sys->pipe(fds) < 0) {
		sys->print("pipe: %r\n");
		return;
	}
	spawn writer(fds[1]);
	b := array[4] of byte;
	n := sys->readn(fds[0], b, 4);
	sys->print("readn %d %s\n", n, string b);
}

writer(fd: ref Sys->FD)
{
	sys->write(fd, array of byte "ab", 2);
	sys->sleep(50);
	sys->write(fd, array of byte "cdef", 4);
}
