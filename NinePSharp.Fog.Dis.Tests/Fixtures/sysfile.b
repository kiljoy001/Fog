implement SysFile;

include "sys.m";
	sys: Sys;

include "draw.m";

SysFile: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_25: create, seek, read, readn, pread and pwrite at the offsets they name, and
# read, seek and pread agree on the same bytes.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	f := sys->create("/tmp/f", Sys->ORDWR, 8r666);
	if(f == nil) {
		sys->print("create: %r\n");
		return;
	}
	sys->print("create %d\n", f != nil);
	sys->print("write %d\n", sys->write(f, array of byte "abcdefgh", 8));
	sys->print("seek %bd\n", sys->seek(f, big 2, Sys->SEEKSTART));

	buf := array[4] of byte;
	n := sys->read(f, buf, 4);
	sys->print("read %d %s\n", n, string buf);

	sys->seek(f, big 1, Sys->SEEKSTART);
	buf3 := array[3] of byte;
	n = sys->readn(f, buf3, 3);
	sys->print("readn %d %s\n", n, string buf3);

	buf2 := array[2] of byte;
	n = sys->pread(f, buf2, 2, big 4);
	sys->print("pread %d %s\n", n, string buf2);

	sys->print("pwrite %d\n", sys->pwrite(f, array of byte "XY", 2, big 0));
	n = sys->read(f, buf2, 2);
	sys->print("after pwrite %d %s\n", n, string buf2);

	sys->seek(f, big 2, Sys->SEEKSTART);
	n = sys->read(f, buf2, 2);
	buf4 := array[2] of byte;
	sys->pread(f, buf4, 2, big 2);
	sys->print("same %d %s %s\n", n, string buf2, string buf4);

	eb := array[10] of byte;
	sys->seek(f, big 0, Sys->SEEKSTART);
	sys->print("readn eof %d\n", sys->readn(f, eb, 10));

	sys->print("seek end %bd\n", sys->seek(f, big 0, Sys->SEEKEND));
	sys->print("seek neg %bd: %r\n", sys->seek(f, big -1, Sys->SEEKSTART));
}
