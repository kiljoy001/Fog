implement SysNamespace;

include "sys.m";
	sys: Sys;

include "draw.m";

SysNamespace: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_05: Sys creates, writes, reopens and reads a file in the process's own
# namespace, so a Fog command of that namespace sees the same file.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	f := sys->create("/tmp/x", Sys->ORDWR, 8r666);
	if(f == nil) {
		sys->print("create: %r\n");
		return;
	}
	sys->write(f, array of byte "data", 4);
	f = sys->open("/tmp/x", Sys->OREAD);
	if(f == nil) {
		sys->print("open: %r\n");
		return;
	}
	buf := array[4] of byte;
	n := sys->read(f, buf, 4);
	if(n != 4) {
		sys->print("read %d: %r\n", n);
		return;
	}
	sys->print("%s\n", string buf);
}
