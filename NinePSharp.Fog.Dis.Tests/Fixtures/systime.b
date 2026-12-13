implement SysTime;

include "sys.m";
	sys: Sys;

include "draw.m";

SysTime: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_30: sleep returns once the kernel's clock has passed the time asked for, and
# millisec reads that clock without going back.
init(nil: ref Draw->Context, nil: list of string)
{
	sys = load Sys Sys->PATH;
	sys->print("millisec nonneg %d\n", sys->millisec() >= 0);
	sys->print("sleep none %d\n", sys->sleep(0));
	sys->print("sleep negative %d\n", sys->sleep(-1));
	before := sys->millisec();
	sys->print("sleep 30 %d\n", sys->sleep(30));
	after := sys->millisec();
	sys->print("elapsed %d\n", after - before >= 30);
	sys->print("millisec back %d\n", after >= before);
}
