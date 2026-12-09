implement TwoExports;

include "sys.m";
	sys: Sys;

include "draw.m";

# A command with a second export, so a module's link table holds more than init. The loader runs
# init and must not require every external link to be init.
TwoExports: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
	other: fn(): int;
};

init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	sys->print("two\n");
}

other(): int
{
	return 0;
}
