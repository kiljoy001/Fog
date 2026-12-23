implement Sysspawn;

# FOG_DIS_08: a Prog binds /tmp/sp/a over /tmp/sp/b and spawns a Prog, which sees the bind; a
# descriptor either opens afterwards is the other's too.
include "sys.m";
	sys: Sys;
include "draw.m";

Sysspawn: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	sys->create("/tmp/sp", Sys->OREAD, Sys->DMDIR|8r755);
	sys->create("/tmp/sp/a", Sys->OREAD, Sys->DMDIR|8r755);
	sys->create("/tmp/sp/b", Sys->OREAD, Sys->DMDIR|8r755);
	sys->create("/tmp/sp/a/marker", Sys->OWRITE, 8r644);
	sys->bind("/tmp/sp/a", "/tmp/sp/b", Sys->MREPL);
	c := chan of int;
	spawn child(c);
	<-c;
	fd := sys->open("/tmp/sp/a/marker", Sys->OREAD);
	sys->dup(fd.fd, 21);
	c <-= 21;
	n := <-c;
	sys->print("parent holds the child's %d\n", sys->fildes(n) != nil);

}

child(c: chan of int)
{
	(ok, nil) := sys->stat("/tmp/sp/b/marker");
	sys->print("child sees the bind %d\n", ok >= 0);
	c <-= 0;
	sys->print("child holds the parent's %d\n", sys->fildes(<-c) != nil);
	fd := sys->open("/tmp/sp/a/marker", Sys->OREAD);
	sys->dup(fd.fd, 22);
	c <-= 22;
}
