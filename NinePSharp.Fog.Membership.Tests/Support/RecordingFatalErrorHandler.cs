using System.Collections.Concurrent;
using Orleans.Runtime;

namespace NinePSharp.Fog.Membership.Tests.Support;

/// <summary>
/// Takes the place of Orleans' handler, which ends the whole process, for a silo that finds the
/// table has given it up: the test sees what went wrong and fails, and the test run goes on.
/// </summary>
internal sealed class RecordingFatalErrorHandler : IFatalErrorHandler
{
    private readonly ConcurrentQueue<string> errors = new();

    internal IReadOnlyCollection<string> Errors => errors;

    public bool IsUnexpected(Exception exception) => true;

    public void OnFatalException(object? sender = null, string? context = null, Exception? exception = null) =>
        errors.Enqueue(context + ": " + exception?.Message);
}
