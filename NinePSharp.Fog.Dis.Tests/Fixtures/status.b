implement Status;

include "sys.m";
include "draw.m";

Status: module
{
	init: fn(nil: ref Draw->Context, argv: list of string);
};

# Dis.feature FOG_DIS_04: argv[1] says how init ends.
init(nil: ref Draw->Context, argv: list of string)
{
	case hd tl argv {
	"fail" =>
		raise "fail:usage";
	"bounds" =>
		raise "array bounds error";
	}
}
