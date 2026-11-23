namespace NinePSharp.Fog.Commands;

// A point of edwards25519 in extended coordinates: x = X/Z, y = Y/Z, T = XY/Z.
internal struct Ge
{
    public Fe X;
    public Fe Y;
    public Fe Z;
    public Fe T;
}

// A point made ready to add: Y + X, Y - X, Z and 2dT.
internal struct GeCached
{
    public Fe Yp;
    public Fe Ym;
    public Fe Z;
    public Fe T2;
}

// A cached point with Z = 1, as the tables hold them.
internal struct GePrecomp
{
    public Fe Yp;
    public Fe Ym;
    public Fe T2;
}
