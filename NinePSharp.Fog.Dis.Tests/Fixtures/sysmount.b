implement SysMount;

include "sys.m";
	sys: Sys;

include "draw.m";

SysMount: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_28: fauth authenticates on the 9P connection the process holds as descriptor
# 3, mount attaches it on /n, and unmount takes it away. The server's opens have iounit 4096.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	c := sys->fildes(3);
	afd := sys->fauth(c, nil);
	sys->print("fauth %d\n", afd != nil);
	if(afd == nil) {
		sys->print("fauth: %r\n");
		return;
	}
	abuf := array[6] of byte;
	n := sys->read(afd, abuf, 6);
	sys->print("auth read %d %s\n", n, string abuf);
	sys->print("auth write %d\n", sys->write(afd, array of byte "glenda", 6));

	sys->print("mount %d\n", sys->mount(c, afd, "/n", Sys->MREPL, nil));
	f := sys->open("/n/notes", Sys->OREAD);
	sys->print("iounit %d\n", sys->iounit(f));
	buf := array[5] of byte;
	n = sys->read(f, buf, 5);
	sys->print("read %d %s\n", n, string buf);

	sys->print("unmount %d\n", sys->unmount("", "/n"));
	sys->print("gone %d\n", sys->open("/n/notes", Sys->OREAD) == nil);
	sys->print("unmount missing %d: %r\n", sys->unmount("", "/n"));
}
