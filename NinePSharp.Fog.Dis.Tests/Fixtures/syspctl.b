implement Syspctl;

# FOG_DIS_09: a Prog spawns a sibling, calls pctl with the flag given, and changes that group: its
# namespace, descriptors or environment. The sibling, still in the process's groups, sees none of
# it, and prints what each saw, as NEWFD leaves the Prog no descriptor to print on.
include "sys.m";
	sys: Sys;
include "draw.m";

Syspctl: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

dir(path: string)
{
	sys->create(path, Sys->OREAD, Sys->DMDIR|8r755);
}

put(path, text: string)
{
	fd := sys->create(path, Sys->OWRITE, 8r644);
	sys->fprint(fd, "%s", text);
}

init(nil: ref Draw->Context, argv: list of string)
{
	sys = load Sys Sys->PATH;
	flag := hd tl argv;
	dir("/tmp/pc");
	dir("/tmp/pc/a");
	dir("/tmp/pc/b");
	put("/tmp/pc/a/marker", "bound");
	asked := chan of string;
	told := chan of string;
	spawn sibling(asked, told);
	if(flag == "NEWNS")
		sys->chdir("/tmp/pc");
	f := 0;
	case flag {
	"FORKNS" => f = Sys->FORKNS;
	"NEWNS" => f = Sys->NEWNS;
	"FORKFD" => f = Sys->FORKFD;
	"NEWFD" => f = Sys->NEWFD;
	"FORKENV" => f = Sys->FORKENV;
	"NEWENV" => f = Sys->NEWENV;
	}
	sys->pctl(f, nil);
	case flag {
	"FORKNS" or "NEWNS" =>
		(a, b) := ("/tmp/pc/a", "/tmp/pc/b");
		if(flag == "NEWNS")
			(a, b) = ("/a", "/b");
		if(sys->bind(a, b, Sys->MREPL) < 0)
			sys->print("bind: %r\n");
		(ok, nil) := sys->stat(b+"/marker");
		asked <-= "namespace " + string (ok >= 0);
	"FORKFD" or "NEWFD" =>
		fd := sys->open("/tmp/pc/a/marker", Sys->OREAD);
		# at 20, which neither group holds otherwise, as NEWFD's open may give 0
		if(fd == nil || sys->dup(fd.fd, 20) != 20)
			asked <-= "descriptors 0 20";
		else
			asked <-= "descriptors 1 20";
	"FORKENV" or "NEWENV" =>
		fd := sys->create("/env/pvar", Sys->OWRITE, 8r644);
		asked <-= "environment " + string (fd != nil && sys->fprint(fd, "changed") == 7);
	}
	<-told;
}

sibling(asked, told: chan of string)
{
	(nil, l) := sys->tokenize(<-asked, " ");
	case hd l {
	"namespace" =>
		(ok, nil) := sys->stat("/tmp/pc/b/marker");
		sys->print("prog sees marker %s\nsibling sees marker %d\n", hd tl l, ok >= 0);
	"descriptors" =>
		sys->print("prog opened %s\nsibling holds it %d\n", hd tl l, sys->fildes(int hd tl tl l) != nil);
	"environment" =>
		sys->print("prog set pvar %s\nsibling has pvar %d\n", hd tl l, sys->open("/env/pvar", Sys->OREAD) != nil);
	}
	told <-= "done";
}
