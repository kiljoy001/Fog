implement Greet;

include "sys.m";
include "draw.m";

# Dis.feature FOG_DIS_35: the library module sysload loads through the process's namespace. Its
# init makes it a command as well, as every fixture both limbos compile is.
Greet: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
	greet: fn(): string;
};

init(nil: ref Draw->Context, nil: list of string)
{
}

greet(): string
{
	return "hello from greet";
}
