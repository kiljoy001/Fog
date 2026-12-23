implement Sysloadprog;

# FOG_DIS_12: a Prog spawns a sibling, forks its namespace and binds /tmp/gsrc, which holds
# greet.dis, over /dis/lib: its load of /dis/lib/greet.dis succeeds, the sibling's returns nil.
include "sys.m";
	sys: Sys;
include "draw.m";

Greet: module
{
	greet: fn(): string;
};

Sysloadprog: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	c := chan of int;
	spawn sibling(c);
	sys->pctl(Sys->FORKNS, nil);
	if(sys->bind("/tmp/gsrc", "/dis/lib", Sys->MREPL) < 0)
		sys->print("bind: %r\n");
	g := load Greet "/dis/lib/greet.dis";
	if(g == nil)
		sys->print("bound nil: %r\n");
	else
		sys->print("bound %s\n", g->greet());
	c <-= 1;
	<-c;
}

sibling(c: chan of int)
{
	<-c;
	g := load Greet "/dis/lib/greet.dis";
	if(g == nil)
		sys->print("sibling nil: %r\n");
	else
		sys->print("sibling %s\n", g->greet());
	c <-= 1;
}
