using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>Captures every log line written by one cluster's silos, for the secret scan.</summary>
public sealed class RecordingLoggerProvider(string clusterId) : ILoggerProvider
{
    private static readonly ConcurrentDictionary<string, ConcurrentQueue<string>> Messages = new(StringComparer.Ordinal);

    /// <summary>Gets the lines one cluster's silos have written.</summary>
    public static IReadOnlyList<string> Recorded(string clusterId)
        => Messages.TryGetValue(clusterId, out ConcurrentQueue<string>? lines) ? lines.ToArray() : [];

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => new RecordingLogger(categoryName, Messages.GetOrAdd(clusterId, _ => new ConcurrentQueue<string>()));

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    private sealed class RecordingLogger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => lines.Enqueue($"{category}: {formatter(state, exception)}");
    }
}
