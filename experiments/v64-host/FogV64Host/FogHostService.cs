using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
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

    private static readonly string[] VpsDirs =
    [
        "host", "host/clip", "host/downloads", "host/fetch", "host/fido",
        "host/ipfs", "host/ipfs/out", "host/net", "host/uploads", "host/usb",
        "host/app", "n", "n/host", "ram", "ram/home", "ram/tmp", "ram/var",
        "ram/n", "ram/n/host", "ram/n/ttf", "ram/n/vp98", "ram/n/o9irc",
        "ram/n/devices",
    ];

    private static readonly string[] VpsFiles =
    [
        "host/clock", "host/time", "host/net/status", "host/notice", "host/usb/devices",
        "host/clip/text", "host/clip/inbox.new", "host/downloads/ctl",
        "host/uploads/ctl", "host/fetch/ctl", "host/ready", "n/host/ready",
        "ready",
    ];

    private static readonly ConcurrentDictionary<long, Pending> Active = new();
    private static HttpClient? http;
    private static Task? initializing;
    private static BrowserFogTree? tree;
    private static FogNinePDispatcher? dispatcher;
    private static long next;
    private static long requests;
    private static long replies;
    private static long reads;
    private static long bytes;
    private static long maxRequestTicks;
    private static long maxPendingTicks;
    private static long started;

    public static void Configure(HttpClient client) => http = client;

    [JSInvokable]
    public static Task Init() => initializing ??= InitAsync();

    [JSInvokable]
    public static Task InitVps() => initializing ??= InitVpsAsync();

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
        Active[id] = new Pending(begin, request[4], BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(5, 2)));
        Interlocked.Increment(ref requests);
        if (request[4] == (byte)MessageTypes.Tread)
        {
            Interlocked.Increment(ref reads);
        }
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
        var pending = Active.Values.ToArray();
        foreach (var item in pending)
        {
            pendingTicks = Math.Max(pendingTicks, now - item.Begin);
        }

        UpdateMax(ref maxPendingTicks, pendingTicks);
        var pendingJson = string.Join(',', pending.Select(item => string.Format(
            CultureInfo.InvariantCulture,
            "{{\"type\":{0},\"tag\":{1},\"ageMs\":{2:0.0}}}",
            item.Type,
            item.Tag,
            TicksToMs(now - item.Begin))));
        var openedJson = string.Join(',', (tree?.Opened ?? []).Select(path => $"\"{path}\""));
        return string.Format(
            CultureInfo.InvariantCulture,
            "{{\"implementation\":\"FogNinePDispatcher/FogSession/FogFileTree\"," +
            "\"requests\":{0},\"replies\":{1},\"pending\":{2},\"bytes\":{3}," +
            "\"maxPendingAgeMs\":{4:0.0},\"maxRequestMs\":{5:0.0},\"uptimeMs\":{6:0.0}," +
            "\"pendingRequests\":[{7}],\"opened\":[{8}],\"reads\":{9}}}",
            requests,
            replies,
            pending.Length,
            bytes,
            TicksToMs(pendingTicks),
            TicksToMs(maxRequestTicks),
            TicksToMs(now - started),
            pendingJson,
            openedJson,
            reads);
    }

    private static async Task InitAsync()
    {
        var client = http ?? throw new InvalidOperationException("HttpClient is not configured");
        tree = new BrowserFogTree();
        foreach (var directory in RootDirs)
        {
            tree.EnsureDirectory(directory);
        }

        foreach (var file in RootFiles)
        {
            tree.AddFile(file, await client.GetByteArrayAsync($"assets/rootfs/{file}"));
        }

        tree.AddFile("n/host/proof", "fog-9p-ok\n"u8.ToArray());
        tree.AddFile("n/host/fromguest", []);
        UseTree();
    }

    private static async Task InitVpsAsync()
    {
        tree = new BrowserFogTree();
        foreach (var directory in VpsDirs)
        {
            tree.EnsureDirectory(directory);
        }

        foreach (var file in VpsFiles)
        {
            tree.AddFile(file, file switch
            {
                "host/net/status" => "online\n"u8.ToArray(),
                "host/notice" => "fog-vps-ok\n"u8.ToArray(),
                _ => [],
            });
        }

        var proof = "fog-vps-ok\n"u8.ToArray();
        tree.AddFile("proof", proof);
        tree.AddFile("host/proof", proof);
        tree.AddFile("n/host/proof", proof);
        UseTree();
    }

    private static void UseTree()
    {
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
            tree!,
            new BrowserFogAttachPolicy(),
            limits,
            TimeProvider.System,
            NullLogger.Instance);
        started = Stopwatch.GetTimestamp();
    }

    [JSInvokable]
    public static string ReadFile(string path)
    {
        var hostTree = tree ?? throw new InvalidOperationException("Fog host is not initialized");
        return Encoding.UTF8.GetString(hostTree.ReadFile(path));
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

    private sealed record Pending(long Begin, byte Type, ushort Tag);
}
