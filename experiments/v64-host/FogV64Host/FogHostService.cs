using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.JSInterop;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Server;
using NinePSharp.Interfaces;
using NinePSharp.Messages;
using NinePSharp.Namespaces;
using NinePSharp.Parser;
using Process = NinePSharp.Fog.Kernel.Process;

namespace FogV64Host;

/// <summary>
/// The page's 9P server: libv86 hands 9P2000 frames to a Fog Kernel process
/// namespace through <see cref="FogKernelDispatcher"/>.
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
        "net", "n", "n/host", "proc", "srv", "mnt", "rc", "rc/lib",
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
    private static Process? process;
    private static FogKernelDispatcher? dispatcher;
    private static string rootPath = "/";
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
            object reply = await server.DispatchAsync("page", parsed.ResultValue, NinePDialect.NineP2000, null);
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
        var openedJson = string.Join(',', (dispatcher?.Opened ?? []).Select(path => $"\"{path}\""));
        return string.Format(
            CultureInfo.InvariantCulture,
            "{{\"implementation\":\"FogKernelDispatcher/FogKernel.Process\"," +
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

    [JSInvokable]
    public static async Task<string> StatFile(string path)
    {
        var host = process ?? throw new InvalidOperationException("Fog host is not initialized");
        try
        {
            Stat stat = await host.StatAsync(Combine(rootPath, path));
            return string.Format(
                CultureInfo.InvariantCulture,
                "{{\"path\":\"{0}\",\"mode\":{1},\"dir\":{2},\"length\":{3}}}",
                path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal),
                stat.Mode,
                (stat.Mode & 0x80000000U) != 0 ? "true" : "false",
                stat.Length);
        }
        catch (SyscallException)
        {
            return "{\"missing\":true}";
        }
    }

    [JSInvokable]
    public static async Task<string> ReadFile(string path)
    {
        var host = process ?? throw new InvalidOperationException("Fog host is not initialized");
        string full = Combine(rootPath, path);
        int fd = await host.OpenAsync(full, NinePConstants.OREAD);
        var data = new List<byte>();
        try
        {
            for (ReadOnlyMemory<byte> chunk; !(chunk = await host.ReadAsync(fd, 8192)).IsEmpty;)
            {
                data.AddRange(chunk.ToArray());
            }
        }
        finally
        {
            await host.CloseAsync(fd);
        }

        return Encoding.UTF8.GetString(data.ToArray());
    }

    private static async Task InitAsync()
    {
        var client = http ?? throw new InvalidOperationException("HttpClient is not configured");
        process = await BootKernelAsync();
        await EnsureDirectory(process, "/bin/base");
        await EnsureDirectory(process, "/bin/base/host");
        rootPath = "/bin/base/rootfs";
        await EnsureDirectory(process, rootPath);
        foreach (var directory in RootDirs)
        {
            await EnsureDirectory(process, Combine(rootPath, directory));
        }

        foreach (var file in RootFiles)
        {
            byte[] content = await client.GetByteArrayAsync($"assets/rootfs/{file}");
            await WriteFile(process, Combine(rootPath, file), content, 0x1EDU);
        }

        await WriteFile(process, "/bin/base/host/proof", "fog-9p-ok\n"u8.ToArray());
        await WriteFile(process, "/bin/base/host/fromguest", []);
        await process.BindAsync(
            "/bin/base/host",
            Combine(rootPath, "n/host"),
            MountFlags.Replace | MountFlags.Create);
        UseProcess();
    }

    private static async Task InitVpsAsync()
    {
        process = await BootKernelAsync();
        await EnsureDirectory(process, "/bin/base");
        rootPath = "/bin/base/vps";
        await EnsureDirectory(process, rootPath);
        foreach (var directory in VpsDirs)
        {
            await EnsureDirectory(process, Combine(rootPath, directory));
        }

        foreach (var file in VpsFiles)
        {
            byte[] content = file switch
            {
                "host/net/status" => "online\n"u8.ToArray(),
                "host/notice" => "fog-vps-ok\n"u8.ToArray(),
                _ => [],
            };
            await WriteFile(process, Combine(rootPath, file), content);
        }

        byte[] proof = "fog-vps-ok\n"u8.ToArray();
        await WriteFile(process, Combine(rootPath, "host/proof"), proof);
        await WriteFile(process, Combine(rootPath, "proof"), proof);
        await process.BindAsync(
            Combine(rootPath, "host"),
            Combine(rootPath, "n/host"),
            MountFlags.Replace | MountFlags.Create);
        UseProcess();
    }

    private static void UseProcess()
    {
        dispatcher = new FogKernelDispatcher(
            process ?? throw new InvalidOperationException("Fog kernel is not booted"),
            rootPath,
            new BrowserFogAttachPolicy());
        started = Stopwatch.GetTimestamp();
    }

    private static async Task<Process> BootKernelAsync()
    {
        var kernel = FogKernel.InMemory(
            new Dictionary<string, ProgramMain>(),
            user: "glenda",
            host: new BrowserHostNetwork(),
            console: new BrowserHostConsole(),
            nvram: HostNvram.None);
        return await kernel.BootAsync();
    }

    private static async Task EnsureDirectory(Process host, string path)
    {
        try
        {
            Stat stat = await host.StatAsync(path);
            if ((stat.Mode & 0x80000000U) != 0)
            {
                return;
            }
        }
        catch (SyscallException)
        {
        }

        await host.CreateAsync(path, NinePConstants.OREAD, 0x800001FFU);
    }

    private static async Task WriteFile(Process host, string path, byte[] content, uint permissions = 0x1A4U)
    {
        int fd;
        try
        {
            fd = await host.OpenAsync(path, NinePConstants.OWRITE | NinePConstants.OTRUNC);
        }
        catch (SyscallException)
        {
            fd = await host.CreateAsync(path, NinePConstants.OWRITE, permissions);
        }

        try
        {
            await host.WriteAsync(fd, content);
        }
        finally
        {
            await host.CloseAsync(fd);
        }
    }

    private static string Combine(string root, string path)
    {
        string name = path.Trim('/');
        if (name.Length == 0)
        {
            return root;
        }

        return root == "/" ? "/" + name : root + "/" + name;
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
