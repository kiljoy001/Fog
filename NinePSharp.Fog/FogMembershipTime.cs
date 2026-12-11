namespace NinePSharp.Fog;

/// <summary>Decimal UTC .NET ticks, range 0..3155378975999999999, normalized without guessing the zone.</summary>
public static class FogMembershipTime
{
    public const long MaximumTicks = 3155378975999999999;

    public static string Format(DateTime value) => throw new NotImplementedException();

    public static DateTime Parse(string text) => throw new NotImplementedException();

    public static long ParseTicks(string text) => throw new NotImplementedException();

    public static string FormatTicks(long ticks) => throw new NotImplementedException();
}
