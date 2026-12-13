implement NoInit;

# Dis.feature FOG_DIS_02: a module with no init, which exec refuses.
NoInit: module
{
	f: fn();
};

f()
{
}
