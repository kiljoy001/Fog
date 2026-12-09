implement SysMeta;

include "sys.m";
	sys: Sys;

include "draw.m";

SysMeta: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_26: stat, fstat, wstat, fwstat and dirread carry Sys->Dir's fields, and
# dirread is one kernel read of entries at a time. /tmp/f holds "hello" with mode 0644.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	nilfd: ref Sys->FD;
	f := sys->open("/tmp/f", Sys->OREAD);
	if(f == nil) {
		sys->print("open: %r\n");
		return;
	}

	(ok, d) := sys->fstat(f);
	sys->print("fstat %d %s %d %d %d\n", ok, d.name, int d.length, d.mode, d.qid.qtype);
	(ok, d) = sys->stat("/tmp/f");
	sys->print("stat %d %s %d %d\n", ok, d.name, int d.length, d.mode);
	(ok, d) = sys->stat("/tmp");
	sys->print("stat dir %d %d %d\n", ok, (d.mode & Sys->DMDIR) != 0, d.qid.qtype);

	# The same stat call's return slot, filled by a success, then a failure, then a success: the
	# failure must zero the Dir, and the success must write 0 after the failure wrote -1.
	path := "/tmp/f";
	for(j := 0; j < 3; j++) {
		(ok, d) = sys->stat(path);
		sys->print("stat loop %d %d\n", ok, int d.length);
		if(j == 0)
			path = "/does/not/exist";
		else
			path = "/tmp/f";
	}
	ffd := nilfd;
	for(k := 0; k < 3; k++) {
		(ok, d) = sys->fstat(ffd);
		sys->print("fstat loop %d %d\n", ok, int d.length);
		if(k == 0)
			ffd = f;
		else
			ffd = nilfd;
	}

	nd := sys->nulldir;
	nd.name = "g";
	sys->print("wstat %d\n", sys->wstat("/tmp/f", nd));
	(rok, rd) := sys->stat("/tmp/g");
	sys->print("renamed %d\n", rok);
	nd = sys->nulldir;
	nd.mode = 8r600;
	sys->print("fwstat %d\n", sys->fwstat(f, nd));
	(fok, fd) := sys->fstat(f);
	sys->print("mode %d\n", fd.mode);

	sys->create("/tmp/dir", Sys->OREAD, Sys->DMDIR | 8r777);
	a := sys->create("/tmp/dir/a", Sys->OWRITE, 8r666);
	sys->write(a, array of byte "x", 1);
	b := sys->create("/tmp/dir/b", Sys->OWRITE, 8r666);
	sys->write(b, array of byte "yy", 2);
	dfd := sys->open("/tmp/dir", Sys->OREAD);
	(n, ds) := sys->dirread(dfd);
	sys->print("dirread %d\n", n);
	for(i := 0; i < n; i++)
		sys->print("entry %s %d\n", ds[i].name, int ds[i].length);
	(n, ds) = sys->dirread(dfd);
	sys->print("dirread end %d %d\n", n, ds == nil);

	sys->create("/tmp/many", Sys->OREAD, Sys->DMDIR | 8r777);
	for(i = 0; i < 40; i++) {
		name := sys->sprint("/tmp/many/file%02d", i);
		m := sys->create(name, Sys->OWRITE, 8r666);
		sys->write(m, array of byte "x", 1);
	}
	mfd := sys->open("/tmp/many", Sys->OREAD);
	(n, ds) = sys->dirread(mfd);
	first := n;
	total := n;
	while(n > 0) {
		(n, ds) = sys->dirread(mfd);
		total += n;
	}
	sys->print("many first ok %d\n", first > 0 && first < 40);
	sys->print("many total %d\n", total);

	(ok, d) = sys->stat("/does/not/exist");
	sys->print("stat missing %d %d: %r\n", ok, int d.length);
	(ok, d) = sys->fstat(nilfd);
	sys->print("fstat nil %d %d: %r\n", ok, int d.length);
}
