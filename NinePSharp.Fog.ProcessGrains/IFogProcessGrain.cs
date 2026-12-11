using Orleans;

namespace NinePSharp.Fog.ProcessGrains;

/// <summary>One Fog process, keyed by its PID.</summary>
public interface IFogProcessGrain : IGrainWithStringKey
{
    /// <summary>Reserves the PID and creates the process at the rfork boundary.</summary>
    Task<FogProcessState> SpawnAsync(FogProcessSpawnModel request);

    /// <summary>Commits an exec image and runs it.</summary>
    Task<FogProcessState> ExecAsync(string path, string[] argv);

    /// <summary>Waits for one child and returns its terminal message.</summary>
    Task<FogWaitmsgModel> WaitAsync();

    /// <summary>Posts a note, or kills the process when the note is kill.</summary>
    Task<FogWaitmsgModel> KillAsync(string note);

    /// <summary>Posts a note without killing the process.</summary>
    Task PostNoteAsync(string note);

    /// <summary>Gets the durable state.</summary>
    Task<FogProcessState> GetStateAsync();
}
