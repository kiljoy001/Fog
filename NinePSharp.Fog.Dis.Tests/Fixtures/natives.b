implement Natives;

include "sys.m";
include "draw.m";
include "math.m";
include "ipints.m";
include "crypt.m";
include "keyring.m";

Natives: module
{
	init: fn(nil: ref Draw->Context, nil: list of string);
};

# Dis.feature FOG_DIS_23: the VM's own modules load in Fog beside its $Sys.
init(nil: ref Draw->Context, nil: list of string)
{
	sys := load Sys Sys->PATH;
	math := load Math Math->PATH;
	ipints := load IPints IPints->PATH;
	crypt := load Crypt Crypt->PATH;
	keyring := load Keyring Keyring->PATH;
	sys->print("%d %d %d %d\n", math != nil, ipints != nil, crypt != nil, keyring != nil);
	sys->print("%d\n", int math->sqrt(16.0));
}
