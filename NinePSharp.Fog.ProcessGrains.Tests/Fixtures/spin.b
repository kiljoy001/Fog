implement Spin;

include "sys.m";
include "draw.m";

Spin: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

init(nil: ref Draw->Context, nil: list of string)
{
	x := 0;
	for (;;) {
		x++;
	}
}
