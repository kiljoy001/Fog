using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Orleans.Runtime;
using Orleans.Storage;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>
/// A test-host storage provider shared by every silo in one test cluster. Production keeps its
/// own provider; this exists so a killed silo does not erase the durable state the spec tests.
/// </summary>
public sealed class SharedMemoryGrainStorage(string clusterId) : IGrainStorage
{
    private static readonly ConcurrentDictionary<string, byte[]> States = new(StringComparer.Ordinal);
    private static readonly ConcurrentQueue<string> Writes = new();
    private static TaskCompletionSource? pausedStarted;
    private static TaskCompletionSource? pausedGate;
    private static TaskCompletionSource? activeGate;

    /// <summary>Clears the recorded writes.</summary>
    public static void ClearRecorded() => Writes.Clear();

    /// <summary>Gets the serialized writes recorded so far.</summary>
    public static IReadOnlyList<string> Recorded() => Writes.ToArray();

    /// <summary>Holds the next process-state write open.</summary>
    public static void PauseNextProcessWrite()
    {
        pausedStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        pausedGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Waits until the held write has started.</summary>
    public static Task WaitForWriteStartedAsync() => pausedStarted?.Task ?? Task.CompletedTask;

    /// <summary>Releases the held write.</summary>
    public static void ReleaseWrite() => activeGate?.TrySetResult();

    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
        => ReadStateAsync(stateName, grainId, grainState, CancellationToken.None);

    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState, CancellationToken cancellationToken)
    {
        if (States.TryGetValue(Key(stateName, grainId), out byte[]? encoded))
        {
            grainState.State = JsonSerializer.Deserialize<T>(encoded) ?? grainState.State;
            grainState.RecordExists = true;
        }

        return Task.CompletedTask;
    }

    public Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
        => WriteStateAsync(stateName, grainId, grainState, CancellationToken.None);

    public async Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState, CancellationToken cancellationToken)
    {
        if (stateName == "fog-process" && pausedGate is { } gate)
        {
            TaskCompletionSource? started = pausedStarted;
            pausedGate = null;
            pausedStarted = null;
            activeGate = gate;
            started?.TrySetResult();
            await gate.Task;
            activeGate = null;
        }

        string encoded = JsonSerializer.Serialize(grainState.State);
        Writes.Enqueue(encoded);
        States[Key(stateName, grainId)] = Encoding.UTF8.GetBytes(encoded);
        grainState.RecordExists = true;
    }

    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
        => ClearStateAsync(stateName, grainId, grainState, CancellationToken.None);

    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState, CancellationToken cancellationToken)
    {
        States.TryRemove(Key(stateName, grainId), out _);
        grainState.RecordExists = false;
        return Task.CompletedTask;
    }

    private string Key(string stateName, GrainId grainId) => $"{clusterId}/{stateName}/{grainId}";
}
