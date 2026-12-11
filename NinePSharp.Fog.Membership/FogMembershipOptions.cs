namespace NinePSharp.Fog.Membership;

/// <summary>Configured identity and bounds for one control host's shared membership table.</summary>
public sealed class FogMembershipOptions
{
    /// <summary>The fixed 9P service name under <c>/control</c>.</summary>
    public const string ServiceName = "fogmember";

    public FogMembershipOptions(
        string serviceId,
        string clusterId,
        TimeSpan maxStaleness,
        int maximumBytes = FogMembershipCodec.DefaultMaximumBytes,
        int maximumRows = FogMembershipCodec.DefaultMaximumRows)
    {
        if (!Identifier(serviceId) || !Identifier(clusterId) || maxStaleness <= TimeSpan.Zero || maximumBytes <= 0 || maximumRows <= 0)
        {
            throw new ArgumentException("Invalid membership options.");
        }

        ServiceId = serviceId;
        ClusterId = clusterId;
        MaxStaleness = maxStaleness;
        MaximumBytes = maximumBytes;
        MaximumRows = maximumRows;
    }

    public string ServiceId { get; }

    public string ClusterId { get; }

    public TimeSpan MaxStaleness { get; }

    public int MaximumBytes { get; }

    public int MaximumRows { get; }

    private static bool Identifier(string value) =>
        value.Length > 0 && value.Length <= 64 && value != "." && value != ".." &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character == '.' || character == '_' || character == '-');
}
