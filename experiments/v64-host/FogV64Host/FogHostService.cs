using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using NinePSharp.Constants;
using NinePSharp.Fog.Server;
using NinePSharp.Interfaces;
using NinePSharp.Parser;

namespace FogV64Host;

/// <summary>
/// The page's 9P server: nine P messages come from v86's handle9p callback,
/// cross into Fog's dispatcher, and go back as one serialized reply.
/// </summary>
public static class FogHostService
{
    private static readonly string[] RootFiles =
    [
        "boot/boot", "boot/init", "bin/rc", "bin/echo", "bin/test",
        "bin/ls", "bin/cat", "rc/lib/rcmain",
    ];

    private static readonly string[] RootDirs =
    [
        "amd64", "amd64/bin", "bin", "boot", "dev", "env", "fd",
        "net", "n", "n/host", "proc", "srv", "mnt",
    ];

    private static readonly ConcurrentDictionary<long, long> Active = new();
    private static HttpClient? http;
    private static Task? initializing;
    private static FogNinePDispatcher? dispatcher;
    private static long next;
    private static long requests;
    private static long replies;
    private static long bytes;
    private static long maxRequestTicks;
    private static long maxPendingTicks;
    private static long started;

    public static void Configure(HttpClient client) => http = client;

    [JSInvokable]
    public static Task Init() => initializing ??= InitAsync();

    [JSInvokable]
    public static async Task<string> Handle(string requestBase64)
    {
        var server = dispatcher ?? throw new InvalidOperationException("Fog host is not initialized");
        var request = Convert.FromBase64String(requestBase64);
        var parsed = NinePParser.parse(NinePDialect.NineP2000, request);
        if (!parsed.IsOk)
        {
            throw new InvalidOperationException(parsed.ErrorValue.ToString());
        }

        var id = Interlocked.Increment(ref next);
        var begin = Stopwatch.GetTimestamp();
        Active[id] = begin;
        Interlocked.Increment(ref requests);
        try
        {
            var reply = await server.DispatchAsync("page", parsed.ResultValue, NinePDialect.NineP2000, null);
            if (ReferenceEquals(reply, FogNinePDispatcher.NoReply))
            {
                return string.Empty;
            }

            if (reply is not ISerializable message)
            {
                throw new InvalidOperationException("Fog returned a non-serializable reply");
            }

            var frame = new byte[message.Size];
            message.WriteTo(frame);
            Interlocked.Increment(ref replies);
            Interlocked.Add(ref bytes, frame.Length);
            return Convert.ToBase64String(frame);
        }
        finally
        {
            var elapsed = Stopwatch.GetTimestamp() - begin;
            UpdateMax(ref maxRequestTicks, elapsed);
            UpdateMax(ref maxPendingTicks, elapsed);
            Active.TryRemove(id, out _);
        }
    }

    [JSInvokable]
    public static string Stats()
    {
        var now = Stopwatch.GetTimestamp();
        var pendingTicks = maxPendingTicks;
        foreach (var begin in Active.Values)
        {
            pendingTicks = Math.Max(pendingTicks, now - begin);
        }

        UpdateMax(ref maxPendingTicks, pendingTicks);
        return string.Format(
            CultureInfo.InvariantCulture,
            "{{\"implementation\":\"FogNinePDispatcher/FogSession/FogFileTree\"," +
            "\"requests\":{0},\"replies\":{1},\"pending\":{2},\"bytes\":{3}," +
            "\"maxPendingAgeMs\":{4:0.0},\"maxRequestMs\":{5:0.0},\"uptimeMs\":{6:0.0}}}",
            requests,
            replies,
            Active.Count,
            bytes,
            TicksToMs(pendingTicks),
            TicksToMs(maxRequestTicks),
            TicksToMs(now - started));
    }

    private static async Task InitAsync()
    {
        var client = http ?? throw new InvalidOperationException("HttpClient is not configured");
        var tree = new BrowserFogTree();
        foreach (var directory in RootDirs)
        {
            tree.EnsureDirectory(directory);
        }

        foreach (var file in RootFiles)
        {
            tree.AddFile(file, await client.GetByteArrayAsync($"assets/rootfs/{file}"));
        }

        tree.AddFile("n/host/proof", "fog-9p-ok\n"u8.ToArray());
        var limits = new FogNinePLimits(
            Sessions: 4,
            FidsPerSession: 64,
            RequestsPerSession: 64,
            MessageSize: 65560,
            SnapshotBytesPerSession: 64L * 1024 * 1024,
            SnapshotLifetime: TimeSpan.FromMinutes(10),
            SessionLifetime: TimeSpan.FromHours(1))
        {
            Drain = TimeSpan.FromSeconds(1),
        };

        dispatcher = new FogNinePDispatcher(
            tree,
            new BrowserFogAttachPolicy(),
            limits,
            TimeProvider.System,
            NullLogger.Instance);
        started = Stopwatch.GetTimestamp();
    }

    private static void UpdateMax(ref long slot, long value)
    {
        while (true)
        {
            var current = Volatile.Read(ref slot);
            if (value <= current)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref slot, value, current) == current)
            {
                return;
            }
        }
    }

    private static double TicksToMs(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}
