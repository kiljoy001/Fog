namespace NinePSharp.Fog.Kernel;

/// <summary>Reaps the OS helper processes a silo started, as a silo stop or a hard loss does.</summary>
public interface IProcessHelperReaper
{
    /// <summary>Kills every helper owned by one silo and waits for its exit with a bound.</summary>
    Task ReapAsync(string owner, TimeSpan timeout, CancellationToken cancellationToken = default);
}
