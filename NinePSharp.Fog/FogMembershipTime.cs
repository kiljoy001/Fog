namespace NinePSharp.Fog;

/// <summary>Decimal UTC .NET ticks, range 0..3155378975999999999, normalized without guessing the zone.</summary>
public static class FogMembershipTime
{
    public const long MaximumTicks = 3155378975999999999;

    public static string Format(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => FormatTicks(value.Ticks),
        DateTimeKind.Local => FormatTicks(value.ToUniversalTime().Ticks),
        _ => value.Ticks == 0 ? "0" : throw new FogException("invalid-request"),
    };

    public static DateTime Parse(string text) => new(ParseTicks(text), DateTimeKind.Utc);

    public static long ParseTicks(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long ticks) ||
            ticks < 0 || ticks > MaximumTicks || FormatTicks(ticks) != text)
        {
            throw new FogException("invalid-request");
        }

        return ticks;
    }

    public static string FormatTicks(long ticks)
    {
        if (ticks is < 0 or > MaximumTicks)
        {
            throw new FogException("invalid-request");
        }

        return ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
