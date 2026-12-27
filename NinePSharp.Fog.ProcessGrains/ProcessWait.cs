namespace NinePSharp.Fog.ProcessGrains;

/// <summary>How long a call that waits for a process to end may take.</summary>
internal static class ProcessWait
{
    /// <summary>
    /// Orleans gives up on any call after 30 seconds unless told otherwise, and a message handed to a
    /// caller that has gone is lost.
    /// </summary>
    public const string Limit = "20.00:00:00";
}
