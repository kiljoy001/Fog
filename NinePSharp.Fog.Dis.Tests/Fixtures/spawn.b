implement Spawn;

include "sys.m";
	sys: Sys;

include "draw.m";

Spawn: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_22: init returns before the Prog it spawned has printed; the process ends
# only when that Prog has.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	spawn later(100);
}

later(n: int)
{
	# work long enough that init has returned
	for(i := 0; i < n; i++)
		sys->sprint("%d", i);
	sys->print("spawned\n");
}
