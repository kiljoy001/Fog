implement SysEdge2;

include "sys.m";
	sys: Sys;

include "draw.m";

SysEdge2: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_24: slice 2's Sys functions at the edges inferno.c gives them. /tmp/data
# holds "abcdefgh". Each failure follows another, so %r shows each call set its own.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	nilfd: ref Sys->FD;
	nilstr: string;
	buf := array[4] of byte;

	if(sys->create(nilstr, Sys->OWRITE, 8r666) == nil)
		sys->print("create nil: %r\n");
	sys->print("seek nil %bd: %r\n", sys->seek(nilfd, big 0, Sys->SEEKSTART));
	sys->print("readn nil fd %d: %r\n", sys->readn(nilfd, buf, 4));
	sys->werrstr("stale");
	sys->print("readn nil fd none %d: %r\n", sys->readn(nilfd, buf, 0));
	sys->print("pread nil fd none %d: %r\n", sys->pread(nilfd, buf, 0, big 0));
	sys->print("pwrite nil fd none %d: %r\n", sys->pwrite(nilfd, buf, 0, big 0));

	f := sys->open("/tmp/data", Sys->ORDWR);
	sys->print("readn nil buf %d\n", sys->readn(f, nil, 4));
	sys->print("readn negative %d\n", sys->readn(f, buf, -1));
	sys->print("readn long %d\n", sys->readn(f, buf, 100));
	sys->print("pread nil fd %d: %r\n", sys->pread(nilfd, buf, 4, big 0));
	sys->print("pread nil buf %d\n", sys->pread(f, nil, 4, big 0));
	sys->print("pread negative %d\n", sys->pread(f, buf, -1, big 0));
	sys->print("pread long %d\n", sys->pread(f, buf, 100, big 0));
	sys->print("pwrite nil fd %d: %r\n", sys->pwrite(nilfd, buf, 4, big 0));
	sys->print("pwrite nil buf %d\n", sys->pwrite(f, nil, 4, big 0));
	sys->print("pwrite negative %d\n", sys->pwrite(f, buf, -1, big 0));
	sys->print("pwrite long %d\n", sys->pwrite(f, buf, 100, big 0));

	sys->print("dup nil %d: %r\n", sys->dup(-1, -1));
	sys->print("fd2path nil %d: %r\n", sys->fd2path(nilfd) == nil);
	sys->print("iounit nil %d: %r\n", sys->iounit(nilfd));

	short := array[1] of ref Sys->FD;
	sys->print("pipe short %d\n", sys->pipe(short));
	sys->print("pipe nil %d\n", sys->pipe(nil));

	(ok, d) := sys->stat(nilstr);
	sys->print("stat nil %d %d: %r\n", ok, int d.length);
	(ok, d) = sys->stat("/does/not/exist");
	sys->print("stat missing %d %d: %r\n", ok, int d.length);
	(ok, d) = sys->fstat(nilfd);
	sys->print("fstat nil %d %d: %r\n", ok, int d.length);

	sys->print("wstat nil %d: %r\n", sys->wstat(nilstr, sys->nulldir));
	sys->print("fwstat nil %d: %r\n", sys->fwstat(nilfd, sys->nulldir));

	(n, ds) := sys->dirread(nilfd);
	sys->print("dirread nil %d: %r\n", n);
	g := sys->open("/tmp/data", Sys->OREAD);
	(n, ds) = sys->dirread(g);
	sys->print("dirread file %d: %r\n", n);
	sh := sys->create("/tmp/short", Sys->OWRITE, 8r666);
	sys->write(sh, array of byte "abc", 3);
	sh = sys->open("/tmp/short", Sys->OREAD);
	(n, ds) = sys->dirread(sh);
	sys->print("dirread short %d: %r\n", n);

	sys->print("remove nil %d: %r\n", sys->remove(nilstr));
	sys->print("chdir nil %d: %r\n", sys->chdir(nilstr));
	sys->print("bind nil %d: %r\n", sys->bind(nilstr, nilstr, Sys->MREPL));
	sys->print("bind old nil %d: %r\n", sys->bind("/tmp", nilstr, Sys->MREPL));
	sys->print("mount nil %d: %r\n", sys->mount(nilfd, nilfd, "/n", Sys->MREPL, nilstr));
	sys->print("unmount nil %d: %r\n", sys->unmount(nilstr, nilstr));
	sys->print("unmount old nil %d: %r\n", sys->unmount("", nilstr));
	sys->print("fauth nil %d: %r\n", sys->fauth(nilfd, nilstr) == nil);

	(msize, vers) := sys->fversion(nilfd, 8192, nilstr);
	sys->print("fversion %d %d: %r\n", msize, vers == nil);

	sys->print("sleep none %d\n", sys->sleep(0));
	sys->print("sleep negative %d\n", sys->sleep(-1));
	sys->print("millisec nonneg %d\n", sys->millisec() >= 0);
}
