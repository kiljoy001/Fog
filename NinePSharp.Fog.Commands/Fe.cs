using System.Runtime.CompilerServices;

namespace NinePSharp.Fog.Commands;

// A number modulo 2^255 - 19 as Monocypher 4.0.2 holds one, after SUPERCOP's ref10: ten signed
// limbs, alternately 26 and 25 bits wide, loosely reduced between operations.
[InlineArray(10)]
internal struct Fe
{
    private int limb;
}
