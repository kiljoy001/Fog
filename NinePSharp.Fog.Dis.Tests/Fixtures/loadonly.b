implement LoadOnly;

include "sys.m";
	sys: Sys;

include "draw.m";

# Never called, so its import group is empty: loading it parses and instantiates only.
Only: module
{
	only: fn();
};

LoadOnly: module
{
	init: fn(nil: ref Draw->Context, argv: list of string);
};

# The fog-dis-load fuzz target's loader: load the one argument's module through the namespace and
# say what load gave.
init(nil: ref Draw->Context, argv: list of string)
{
	sys = load Sys Sys->PATH;
	o := load Only hd tl argv;
	if(o == nil)
		sys->print("nil: %r\n");
	else
		sys->print("loaded\n");
}
