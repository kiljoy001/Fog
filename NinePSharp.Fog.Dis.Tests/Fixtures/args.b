implement Args;

include "sys.m";
include "draw.m";

Args: module
{
	init: fn(ctxt: ref Draw->Context, argv: list of string);
};

# Dis.feature FOG_DIS_01: prints the argv init receives, joined by spaces, and whether ctxt is nil.
init(ctxt: ref Draw->Context, argv: list of string)
{
	sys := load Sys Sys->PATH;
	s := "";
	for(; argv != nil; argv = tl argv){
		if(s != "")
			s += " ";
		s += hd argv;
	}
	if(ctxt != nil)
		s += " ctxt";
	sys->print("%s\n", s);
}
