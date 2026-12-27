using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Orleans.Runtime;
using Orleans.Storage;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>
/// A test-host storage provider shared by every silo in one test cluster. Production keeps its
/// own provider; this exists so a killed silo does not erase the durable state the spec tests.
/// As that one does, a write takes time and is refused if the state has been written since the
/// etag it was given.
/// </summary>
public sealed class SharedMemoryGrainStorage(string clusterId) : IGrainStorage
{
    private static readonly ConcurrentDictionary<string, Record> States = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, ConcurrentQueue<string>> Writes = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, int> Counts = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, HeldWrite> Armed = new(StringComparer.Ordinal);

    /// <summary>Gets the serialized writes one cluster has made.</summary>
    public static IReadOnlyList<string> Recorded(string clusterId)
        => Writes.TryGetValue(clusterId, out ConcurrentQueue<string>? writes) ? writes.ToArray() : [];

    /// <summary>Gets what one cluster has stored for a grain, or null.</summary>
    public static T? Stored<T>(string clusterId, string stateName, GrainId grainId)
        where T : class
        => States.TryGetValue($"{clusterId}/{stateName}/{grainId}", out Record? stored) ? JsonSerializer.Deserialize<T>(stored.State) : null;

    /// <summary>Puts a grain's state in one cluster's storage, as if the grain had written it.</summary>
    public static void Store<T>(string clusterId, string stateName, GrainId grainId, T state)
        => States.AddOrUpdate(
            $"{clusterId}/{stateName}/{grainId}",
            _ => new Record(1, JsonSerializer.SerializeToUtf8Bytes(state)),
            (_, before) => new Record(before.Writes + 1, JsonSerializer.SerializeToUtf8Bytes(state)));

    /// <summary>Gets how often one cluster has stored a grain's state.</summary>
    public static int WriteCount(string clusterId, string stateName, GrainId grainId)
        => Counts.GetValueOrDefault($"{clusterId}/{stateName}/{grainId}");

    /// <summary>Holds one cluster's next process-state write open until it is released.</summary>
    public static HeldWrite HoldNextProcessWrite(string clusterId) => Armed[clusterId] = new HeldWrite();

    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
        => ReadStateAsync(stateName, grainId, grainState, CancellationToken.None);

    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState, CancellationToken cancellationToken)
    {
        if (States.TryGetValue(Key(stateName, grainId), out Record? stored))
        {
            grainState.State = JsonSerializer.Deserialize<T>(stored.State) ?? grainState.State;
            grainState.ETag = Etag(stored);
            grainState.RecordExists = true;
        }

        return Task.CompletedTask;
    }

    public Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
        => WriteStateAsync(stateName, grainId, grainState, CancellationToken.None);

    public async Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState, CancellationToken cancellationToken)
    {
        string? etag = grainState.ETag;
        string encoded = JsonSerializer.Serialize(grainState.State);
        await Task.Yield();
        if (stateName == "fog-process" && Armed.TryRemove(clusterId, out HeldWrite? held))
        {
            await held.HoldAsync();
        }

        string key = Key(stateName, grainId);
        States.TryGetValue(key, out Record? before);
        var next = new Record((before?.Writes ?? 0) + 1, Encoding.UTF8.GetBytes(encoded));
        if (Etag(before) != etag || !(before is null ? States.TryAdd(key, next) : States.TryUpdate(key, next, before)))
        {
            throw new InconsistentStateException($"The state {stateName} of {grainId} has changed since it was read.", Etag(before), etag);
        }

        Writes.GetOrAdd(clusterId, _ => new ConcurrentQueue<string>()).Enqueue(encoded);
        Counts.AddOrUpdate(key, 1, (_, count) => count + 1);
        grainState.ETag = Etag(next);
        grainState.RecordExists = true;
    }

    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
        => ClearStateAsync(stateName, grainId, grainState, CancellationToken.None);

    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState, CancellationToken cancellationToken)
    {
        States.TryRemove(Key(stateName, grainId), out _);
        grainState.ETag = null;
        grainState.RecordExists = false;
        return Task.CompletedTask;
    }

    private static string? Etag(Record? record) => record?.Writes.ToString(CultureInfo.InvariantCulture);

    private string Key(string stateName, GrainId grainId) => $"{clusterId}/{stateName}/{grainId}";

    /// <summary>One write held open. Released before it starts, it is not held at all.</summary>
    public sealed class HeldWrite
    {
        private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Gets a task that ends when the write has started.</summary>
        public Task Started => started.Task;

        /// <summary>Releases the write.</summary>
        public void Release() => gate.TrySetResult();

        internal Task HoldAsync()
        {
            started.TrySetResult();
            return gate.Task;
        }
    }

    private sealed record Record(long Writes, byte[] State)
    {
        public bool Equals(Record? other) => ReferenceEquals(this, other);

        public override int GetHashCode() => Writes.GetHashCode();
    }
}
