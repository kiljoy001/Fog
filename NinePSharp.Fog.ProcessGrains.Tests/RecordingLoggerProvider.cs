using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>Captures every log line written by the test silos, for the secret scan.</summary>
public sealed class RecordingLoggerProvider : ILoggerProvider
{
    private static readonly ConcurrentQueue<string> Messages = new();

    /// <summary>Clears the captured lines.</summary>
    public static void Clear() => Messages.Clear();

    /// <summary>Gets the captured lines.</summary>
    public static IReadOnlyList<string> Recorded() => Messages.ToArray();

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName) => new RecordingLogger(categoryName);

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    private sealed class RecordingLogger(string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Enqueue($"{category}: {formatter(state, exception)}");
    }
}
