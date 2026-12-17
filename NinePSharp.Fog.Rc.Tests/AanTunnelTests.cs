using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Commands;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// The tunnel's framing, acknowledgement, loss and keepalive paths, driven over kernel pipes.
public sealed class AanTunnelTests : IAsyncLifetime
{
    private const uint NoMessage = uint.MaxValue;
    private static readonly Type TunnelType = typeof(Aan).GetNestedType("Tunnel", BindingFlags.NonPublic)!;
    private static readonly Type BufType = TunnelType.GetNestedType("Buf", BindingFlags.NonPublic)!;
    private FogKernel kernel = null!;
    private Process init = null!;

    public async Task InitializeAsync()
    {
        kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(Commands.Commands.All), "glenda");
        init = await kernel.BootAsync();
        for (int i = 0; i < 3; i++)
        {
            await init.OpenAsync("/dev/null", NinePConstants.ORDWR);
        }
    }

    public Task DisposeAsync()
    {
        foreach (Process process in kernel.Processes.Values)
        {
            process.Kill();
        }

        return Task.CompletedTask;
    }

    [Fact(Timeout = 20000)]
    public async Task MainRunsATunnelAndExitsWhenInputEnds()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            await init.CloseAsync(0);
            int nullfd = await init.OpenAsync("/dev/null", NinePConstants.OREAD);
            if (nullfd != 0)
            {
                await init.DupAsync(nullfd, 0);
                await init.CloseAsync(nullfd);
            }

            Task main = Task.Run(() => Aan.MainAsync(init, ["aan", "-c", $"tcp!127.0.0.1!{port}"]));
            using TcpClient peer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(2));
            ExitException exit = await Assert.ThrowsAsync<ExitException>(() => main.WaitAsync(TimeSpan.FromSeconds(2)));
            Assert.Equal(string.Empty, exit.Message);
            byte[] frame = await ReadStreamAsync(peer.GetStream(), 12);
            Assert.Equal((0u, 0u, 0u), (U32(frame, 0), U32(frame, 4), U32(frame, 8)));
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact(Timeout = 20000)]
    public async Task MainUsageWritesTheUsageAndExitsAndSilencesAClosedErrorDescriptor()
    {
        int file = await init.CreateAsync("/tmp/aan-err", NinePConstants.OWRITE, 0b110_110_110);
        await init.DupAsync(file, 2);
        await init.CloseAsync(file);
        ExitException exit = await Assert.ThrowsAsync<ExitException>(() => Aan.MainAsync(init, ["aan"]));
        Assert.Equal("usage", exit.Message);
        int read = await init.OpenAsync("/tmp/aan-err", NinePConstants.OREAD);
        string text = Encoding.UTF8.GetString((await init.ReadAsync(read, 256)).Span);
        await init.CloseAsync(read);
        Assert.Equal("usage: aan [-cd] [-m maxto] dialstring|netdir\n", text);
        await init.CloseAsync(2);
        exit = await Assert.ThrowsAsync<ExitException>(() => Aan.MainAsync(init, ["aan"]));
        Assert.Equal("usage", exit.Message);
    }

    [Fact]
    public void ParseLeavesTheAddressEmptyWhenThereIsNotOne()
    {
        Assert.Equal(string.Empty, Aan.Parse(["aan"]).Address);
        Assert.Equal(string.Empty, Aan.Parse(["aan", "one", "two"]).Address);
        Assert.Equal(string.Empty, Aan.Parse(["aan", "-m"]).Address);
        Assert.True(Aan.Parse(["aan", "-m"]).Usage);
        Assert.Equal("netdir", Aan.Parse(["aan", "netdir"]).Address);
        Assert.Equal("netdir", Aan.Parse(["aan", "-d", "netdir"]).Address);
        Aan.Options plain = Aan.Parse(["aan", "-m", "x", "netdir"]);
        Assert.False(plain.Client);
        Assert.False(plain.Debug);
        Assert.False(plain.Usage);
        Assert.Equal(0, plain.MaxTo);
        Assert.True(Aan.Parse(["aan", "-c", "netdir"]).Client);
        Assert.True(Aan.Parse(["aan", "-d", "netdir"]).Debug);
        Assert.True(Aan.Parse(["aan", "-z", "netdir"]).Usage);
    }

    [Fact]
    public void NewTunnelStartsWithNoDescriptor()
    {
        object tunnel = NewTunnel();

        Assert.Equal(-1, Get<int>(tunnel, "netfd"));
        Assert.Equal(0, QueueCount(tunnel));
        Assert.False(Get<bool>(tunnel, "done"));
        Assert.False(Get<bool>(tunnel, "failed"));
    }

    [Fact(Timeout = 20000)]
    public async Task SendAndSynchronizeWriteFramingAndRecordFailures()
    {
        object tunnel = NewTunnel();
        (int read, int write) = await init.PipeAsync();
        Set(tunnel, "netfd", write);
        Set(tunnel, "inmsg", 7u);
        object buffer = NewBuf(3, 42, "abc"u8.ToArray());

        await TaskOf(tunnel, "SendAsync", buffer);
        byte[] frame = await ReadExactAsync(read, 15);
        Assert.Equal((3u, 42u, 7u), (U32(frame, 0), U32(frame, 4), U32(frame, 8)));
        Assert.Equal("abc", Encoding.ASCII.GetString(frame, 12, 3));
        Assert.Equal(1, QueueCount(tunnel));
        Assert.False(Get<bool>(tunnel, "done"));

        object empty = NewBuf(0, 5, []);
        await TaskOf(tunnel, "SendAsync", empty);
        byte[] end = await ReadExactAsync(read, 12);
        Assert.Equal((0u, 5u, 7u), (U32(end, 0), U32(end, 4), U32(end, 8)));
        Assert.True(Get<bool>(tunnel, "done"));

        object offline = NewTunnel();
        Set(offline, "netfd", -1);
        await TaskOf(offline, "SendAsync", NewBuf(1, 1, [1]));
        Assert.Equal(1, QueueCount(offline));
        Assert.False(Get<bool>(offline, "failed"));

        object failing = NewTunnel();
        Set(failing, "netfd", 9999);
        await TaskOf(failing, "SendAsync", NewBuf(1, 1, [1]));
        Assert.True(Get<bool>(failing, "failed"));
        Assert.False(Get<bool>(failing, "done"));

        object failingEmpty = NewTunnel();
        Set(failingEmpty, "netfd", 9999);
        await TaskOf(failingEmpty, "SendAsync", NewBuf(0, 6, []));
        Assert.True(Get<bool>(failingEmpty, "failed"));
        Assert.False(Get<bool>(failingEmpty, "done"));

        object sync = NewTunnel();
        (int syncRead, int syncWrite) = await init.PipeAsync();
        Set(sync, "netfd", -1);
        await TaskOf(sync, "SendAsync", NewBuf(2, 10, "hi"u8.ToArray()));
        await TaskOf(sync, "SendAsync", NewBuf(1, 11, [9]));
        Set(sync, "netfd", syncWrite);
        Set(sync, "inmsg", 9u);
        await TaskOf(sync, "SynchronizeAsync");
        byte[] first = await ReadExactAsync(syncRead, 14);
        byte[] second = await ReadExactAsync(syncRead, 13);
        Assert.Equal((2u, 10u, 9u), (U32(first, 0), U32(first, 4), U32(first, 8)));
        Assert.Equal("hi", Encoding.ASCII.GetString(first, 12, 2));
        Assert.Equal((1u, 11u, 9u), (U32(second, 0), U32(second, 4), U32(second, 8)));

        Set(sync, "netfd", 9999);
        Set(sync, "failed", false);
        await TaskOf(sync, "SynchronizeAsync");
        Assert.True(Get<bool>(sync, "failed"));
    }

    [Fact(Timeout = 20000)]
    public async Task SendRawAndReadExactCoverSuccessPartialAndFailure()
    {
        object tunnel = NewTunnel();
        (int read, int write) = await init.PipeAsync();
        Set(tunnel, "netfd", write);
        Assert.True(await BoolOf(tunnel, "SendRawAsync", "hello"u8.ToArray()).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal("hello", Encoding.ASCII.GetString(await ReadExactAsync(read, 5)));
        Set(tunnel, "netfd", -1);
        Assert.False(await BoolOf(tunnel, "SendRawAsync", new byte[] { 1 }).WaitAsync(TimeSpan.FromSeconds(2)));
        Set(tunnel, "netfd", 9999);
        Assert.False(await BoolOf(tunnel, "SendRawAsync", new byte[] { 1 }).WaitAsync(TimeSpan.FromSeconds(2)));

        (int partialRead, int partialWrite) = await init.PipeAsync();
        byte[] target = new byte[4];
        Task<bool> reading = ReadExactTask(tunnel, partialRead, target);
        await init.WriteAsync(partialWrite, new byte[] { 1, 2 });
        await Task.Delay(50);
        await init.WriteAsync(partialWrite, new byte[] { 3, 4, 5, 6 });
        Assert.True(await reading.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal([1, 2, 3, 4], target);
        byte[] left = (await init.ReadAsync(partialRead, 2)).ToArray();
        Assert.Equal([5, 6], left);

        (int emptyRead, int closedWrite) = await init.PipeAsync();
        await init.CloseAsync(closedWrite);
        Assert.False(await ReadExactTask(tunnel, emptyRead, new byte[4]).WaitAsync(TimeSpan.FromSeconds(2)));
        (int closedRead, int closeWrite2) = await init.PipeAsync();
        await init.CloseAsync(closedRead);
        await init.CloseAsync(closeWrite2);
        Assert.False(await ReadExactTask(tunnel, closedRead, new byte[4]).WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact(Timeout = 20000)]
    public async Task AckReleasesMessagesAndReturnsBuffersToThePool()
    {
        object tunnel = NewTunnel();
        DrainEmpty(tunnel);
        Set(tunnel, "netfd", -1);
        object first = NewBuf(1, 100, "a"u8.ToArray());
        object second = NewBuf(1, 101, "b"u8.ToArray());
        await TaskOf(tunnel, "SendAsync", first);
        await TaskOf(tunnel, "SendAsync", second);

        await TaskOf(tunnel, "AckAsync", 2u);

        Assert.Equal(2u, Get<uint>(tunnel, "lastacked"));
        Assert.Equal(0, QueueCount(tunnel));
        object? returnedFirst = TakeEmpty(tunnel);
        object? returnedSecond = TakeEmpty(tunnel);
        Assert.NotNull(returnedFirst);
        Assert.NotNull(returnedSecond);
        Assert.Equal(NoMessage, GetBufMessage(returnedFirst!));
        Assert.Equal(NoMessage, GetBufMessage(returnedSecond!));
        Assert.Null(TakeEmpty(tunnel));
        await TaskOf(tunnel, "AckAsync", 1u);
        Assert.Equal(2u, Get<uint>(tunnel, "lastacked"));

        object same = NewTunnel();
        DrainEmpty(same);
        Set(same, "netfd", -1);
        await TaskOf(same, "SendAsync", NewBuf(1, 7, [1]));
        await TaskOf(same, "AckAsync", 0u);
        Assert.Equal(0u, Get<uint>(same, "lastacked"));
        Assert.Equal(1, QueueCount(same));
        Assert.Null(TakeEmpty(same));

        object wrapped = NewTunnel();
        DrainEmpty(wrapped);
        Set(wrapped, "netfd", -1);
        Set(wrapped, "lastacked", uint.MaxValue);
        await TaskOf(wrapped, "SendAsync", NewBuf(1, 8, [1]));
        await TaskOf(wrapped, "AckAsync", 1u);
        Assert.Equal(0u, Get<uint>(wrapped, "lastacked"));
        Assert.Equal(0, QueueCount(wrapped));
        Assert.NotNull(TakeEmpty(wrapped));

        object shortQueue = NewTunnel();
        DrainEmpty(shortQueue);
        Set(shortQueue, "netfd", -1);
        await TaskOf(shortQueue, "SendAsync", NewBuf(1, 1, [1]));
        await TaskOf(shortQueue, "AckAsync", 5u);
        Assert.Equal(1u, Get<uint>(shortQueue, "lastacked"));
        Assert.Equal(0, QueueCount(shortQueue));
    }

    [Fact(Timeout = 20000)]
    public async Task LostClosesOnlyTheCurrentGenerationAndCloseSwallowsAClosedDescriptor()
    {
        object tunnel = NewTunnel();
        (int read, int write) = await init.PipeAsync();
        Set(tunnel, "netfd", write);
        Set(tunnel, "generation", 5);
        await TaskOf(tunnel, "LostAsync", 5);
        Assert.Equal(-1, Get<int>(tunnel, "netfd"));
        await Assert.ThrowsAsync<SyscallException>(() => init.CloseAsync(write).AsTask());

        (int read2, int write2) = await init.PipeAsync();
        Set(tunnel, "netfd", write2);
        Set(tunnel, "generation", 6);
        await TaskOf(tunnel, "LostAsync", 4);
        Assert.Equal(write2, Get<int>(tunnel, "netfd"));
        await init.CloseAsync(write2);
        await init.CloseAsync(read2);

        Set(tunnel, "netfd", -1);
        await TaskOf(tunnel, "CloseNetAsync");
        Assert.Equal(-1, Get<int>(tunnel, "netfd"));
        Set(tunnel, "netfd", write);
        await TaskOf(tunnel, "CloseNetAsync");
        Assert.Equal(-1, Get<int>(tunnel, "netfd"));
    }

    [Fact(Timeout = 20000)]
    public async Task FromNetHandlesKeepaliveMismatchedMessagesDataAcksAndCompletion()
    {
        object tunnel = NewTunnel();
        (int netRead, int netPeer) = await init.PipeAsync();
        (int inputRead, int inputWrite) = await init.PipeAsync();
        await init.DupAsync(inputWrite, 1);
        await init.CloseAsync(inputWrite);
        Set(tunnel, "netfd", netRead);
        Set(tunnel, "inmsg", 0u);
        Set(tunnel, "lastacked", 0u);
        Set(tunnel, "lostsync", 4);
        Assert.NotNull(TakeEmpty(tunnel));
        Set(tunnel, "netfd", -1);
        await TaskOf(tunnel, "SendAsync", NewBuf(1, 7, "x"u8.ToArray()));
        Set(tunnel, "netfd", netRead);
        byte[] stream = [
            .. Frame(0, NoMessage, 0),
            .. Frame(3, 99, 0, "zzz"u8.ToArray()),
            .. Frame(3, 0, 1, "abc"u8.ToArray()),
            .. Frame(0, 0, 1),
        ];
        await init.WriteAsync(netPeer, stream);
        object?[] args = [CancellationToken.None];
        Task task = (Task)TunnelType.GetMethod("FromNetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(tunnel, args)!;

        await task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True(Get<bool>(tunnel, "done"));
        Assert.Equal(0, Get<int>(tunnel, "lostsync"));
        Assert.Equal(1u, Get<uint>(tunnel, "inmsg"));
        Assert.Equal(1u, Get<uint>(tunnel, "lastacked"));
        Assert.Equal("abc", Encoding.ASCII.GetString((await init.ReadAsync(inputRead, 3)).Span));
        Assert.NotNull(TakeEmpty(tunnel));
        _ = inputRead;
    }

    [Fact(Timeout = 20000)]
    public async Task FromNetLosesOnOversizeShortReadClosedOutputAndNegativeWait()
    {
        object finished = NewTunnel();
        Set(finished, "done", true);
        Set(finished, "netfd", -1);
        await FromNetTask(finished, CancellationToken.None).WaitAsync(TimeSpan.FromMilliseconds(500));

        object boundary = NewTunnel();
        (int boundaryRead, int boundaryPeer) = await init.PipeAsync();
        await init.DupAsync(boundaryRead, 1);
        Set(boundary, "netfd", boundaryRead);
        byte[] boundaryData = new byte[8192];
        byte[] boundaryFrame = [.. Frame(8192, 99, 0), .. boundaryData];
        await init.WriteAsync(boundaryPeer, boundaryFrame);
        await init.WriteAsync(boundaryPeer, Frame(0, 0, 0));
        await FromNetTask(boundary, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(boundaryRead, Get<int>(boundary, "netfd"));

        object tunnel = NewTunnel();
        (int netRead, int netPeer) = await init.PipeAsync();
        Set(tunnel, "netfd", netRead);
        await init.WriteAsync(netPeer, Frame(9000, 0, 0));
        Task task = FromNetTask(tunnel, CancellationToken.None);
        await task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(-1, Get<int>(tunnel, "netfd"));

        object shortTunnel = NewTunnel();
        (int shortRead, int shortPeer) = await init.PipeAsync();
        Set(shortTunnel, "netfd", shortRead);
        byte[] shortFrame = [.. Frame(3, 0, 0), 1];
        await init.WriteAsync(shortPeer, shortFrame);
        await init.CloseAsync(shortPeer);
        await FromNetTask(shortTunnel, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(-1, Get<int>(shortTunnel, "netfd"));

        object eofTunnel = NewTunnel();
        (int eofRead, int eofPeer) = await init.PipeAsync();
        Set(eofTunnel, "netfd", eofRead);
        await init.CloseAsync(eofPeer);
        await FromNetTask(eofTunnel, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(-1, Get<int>(eofTunnel, "netfd"));

        object outputTunnel = NewTunnel();
        (int outNetRead, int outNetPeer) = await init.PipeAsync();
        await init.CloseAsync(1);
        Set(outputTunnel, "netfd", outNetRead);
        await init.WriteAsync(outNetPeer, Frame(1, 0, 0, [42]));
        await FromNetTask(outputTunnel, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(Get<bool>(outputTunnel, "done"));

        object waiting = NewTunnel();
        Set(waiting, "netfd", -1);
        using var cancel = new CancellationTokenSource();
        cancel.CancelAfter(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => FromNetTask(waiting, cancel.Token).WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact(Timeout = 20000)]
    public async Task TimerSendsKeepaliveAfterADelayAndMarksFailedAfterLosses()
    {
        object tunnel = NewTunnel();
        (int read, int write) = await init.PipeAsync();
        Set(tunnel, "netfd", write);
        Set(tunnel, "lostsync", 2);
        Set(tunnel, "inmsg", 7u);
        Task timer = TaskOf(tunnel, "TimerAsync");
        await Task.Delay(200);
        Assert.Equal(0, (await init.PipeReadinessAsync(read))?.Queued);
        Set(tunnel, "done", true);
        byte[] header = await ReadExactAsync(read, 12).WaitAsync(TimeSpan.FromSeconds(6));
        await timer.WaitAsync(TimeSpan.FromSeconds(6));
        Assert.Equal((0u, NoMessage, 7u), (U32(header, 0), U32(header, 4), U32(header, 8)));
        Assert.Equal(3, Get<int>(tunnel, "lostsync"));
        Assert.True(Get<bool>(tunnel, "failed"));

        object boundary = NewTunnel();
        (int boundaryRead, int boundaryWrite) = await init.PipeAsync();
        Set(boundary, "netfd", boundaryWrite);
        Set(boundary, "lostsync", 1);
        Task boundaryTimer = TaskOf(boundary, "TimerAsync");
        Set(boundary, "done", true);
        await boundaryTimer.WaitAsync(TimeSpan.FromSeconds(6));
        Assert.Equal(2, Get<int>(boundary, "lostsync"));
        Assert.False(Get<bool>(boundary, "failed"));

        object quiet = NewTunnel();
        object failing = NewTunnel();
        object zero = NewTunnel();
        Set(quiet, "netfd", -1);
        Set(failing, "netfd", 9999);
        Set(failing, "lostsync", 2);
        Set(zero, "netfd", 0);
        Task quietTimer = TaskOf(quiet, "TimerAsync");
        Task failingTimer = TaskOf(failing, "TimerAsync");
        Task zeroTimer = TaskOf(zero, "TimerAsync");
        Set(quiet, "done", true);
        Set(failing, "done", true);
        Set(zero, "done", true);
        await Task.WhenAll(quietTimer, failingTimer, zeroTimer).WaitAsync(TimeSpan.FromSeconds(6));
        Assert.False(Get<bool>(quiet, "failed"));
        Assert.True(Get<bool>(failing, "failed"));
        Assert.Equal(2, Get<int>(failing, "lostsync"));
        Assert.Equal(1, Get<int>(zero, "lostsync"));
        _ = boundaryRead;
        _ = boundaryWrite;
    }

    [Fact(Timeout = 20000)]
    public async Task ConnectRefusesARefusedClientDial()
    {
        object tunnel = NewTunnel("tcp!127.0.0.1!1", true);
        MethodInfo connect = TunnelType.GetMethod("ConnectAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        Task<int> result = Task.Run(() => (Task<int>)connect.Invoke(tunnel, [1])!);

        SyscallException error = await Assert.ThrowsAsync<SyscallException>(() => result.WaitAsync(TimeSpan.FromSeconds(2)));

        Assert.Contains("refused", error.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 20000)]
    public async Task ConnectRetriesANonRefusedFailureAfterTheDelayAndCanUseZeroDescriptor()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            object tunnel = NewTunnel("tcp!no-such-host.invalid!1", true);
            MethodInfo connect = TunnelType.GetMethod("ConnectAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            Task<int> result = Task.Run(() => (Task<int>)connect.Invoke(tunnel, [1])!);
            await Task.Delay(300);
            Assert.False(result.IsCompleted);
            TunnelType.GetField("address", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(tunnel, $"tcp!127.0.0.1!{port}");
            Task<TcpClient> accepted = listener.AcceptTcpClientAsync();
            int fd = await result.WaitAsync(TimeSpan.FromSeconds(4));
            using TcpClient peer = await accepted.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(900), $"retry lasted {stopwatch.Elapsed}");
            Assert.True(fd >= 0);
            await init.CloseAsync(fd);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact(Timeout = 20000)]
    public async Task ZeroDescriptorSendsReceivesAndCloses()
    {
        (int read, int write) = await init.PipeAsync();
        await init.DupAsync(write, 0);
        await init.CloseAsync(write);
        object tunnel = NewTunnel();
        Set(tunnel, "netfd", 0);
        await TaskOf(tunnel, "SendAsync", NewBuf(1, 9, "z"u8.ToArray()));
        byte[] frame = await ReadExactAsync(read, 13);
        Assert.Equal((1u, 9u, 0u), (U32(frame, 0), U32(frame, 4), U32(frame, 8)));
        Assert.Equal("z", Encoding.ASCII.GetString(frame, 12, 1));
        Assert.False(Get<bool>(tunnel, "failed"));
        Set(tunnel, "netfd", 0);
        await TaskOf(tunnel, "CloseNetAsync");
        Assert.Equal(-1, Get<int>(tunnel, "netfd"));
        await Assert.ThrowsAsync<SyscallException>(async () => await init.CloseAsync(0));
    }

    [Fact(Timeout = 20000)]
    public async Task OneDescriptorSendsRawAndCloses()
    {
        (int read, int write) = await init.PipeAsync();
        await init.DupAsync(write, 1);
        await init.CloseAsync(write);
        object tunnel = NewTunnel();
        Set(tunnel, "netfd", 1);
        Assert.True(await BoolOf(tunnel, "SendRawAsync", "y"u8.ToArray()).WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal("y", Encoding.ASCII.GetString((await init.ReadAsync(read, 1)).Span));
        await TaskOf(tunnel, "CloseNetAsync");
        Assert.Equal(-1, Get<int>(tunnel, "netfd"));
        await Assert.ThrowsAsync<SyscallException>(async () => await init.CloseAsync(1));
    }

    [Fact(Timeout = 20000)]
    public async Task ReconnectCancelsClosesAndResendsPendingBuffers()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            object tunnel = NewTunnel($"tcp!127.0.0.1!{port}", true);
            DrainEmpty(tunnel);
            Set(tunnel, "netfd", -1);
            await TaskOf(tunnel, "SendAsync", NewBuf(3, 77, "abc"u8.ToArray()));
            (int oldRead, int oldWrite) = await init.PipeAsync();
            Set(tunnel, "netfd", oldWrite);
            Set(tunnel, "failed", true);
            Set(tunnel, "lostsync", 4);
            Set(tunnel, "inmsg", 5u);
            CancellationTokenSource oldConnection = Get<CancellationTokenSource>(tunnel, "connection");

            Task reconnecting = TaskOf(tunnel, "ReconnectAsync");
            using TcpClient peer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(2));
            await reconnecting.WaitAsync(TimeSpan.FromSeconds(2));

            byte[] frame = new byte[15];
            await peer.GetStream().ReadExactlyAsync(frame).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal((3u, 77u, 5u), (U32(frame, 0), U32(frame, 4), U32(frame, 8)));
            Assert.Equal("abc", Encoding.ASCII.GetString(frame, 12, 3));
            Assert.True(oldConnection.IsCancellationRequested);
            await Assert.ThrowsAsync<SyscallException>(async () => await init.CloseAsync(oldWrite));
            Assert.Equal(1, Get<int>(tunnel, "generation"));
            Assert.Equal(0, Get<int>(tunnel, "lostsync"));
            Assert.False(Get<bool>(tunnel, "failed"));
            Assert.True(Get<int>(tunnel, "netfd") >= 0);
            Set(tunnel, "done", true);
            await TaskOf(tunnel, "CloseNetAsync");
            await init.CloseAsync(oldRead);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact(Timeout = 20000)]
    public async Task RunAsyncSendsTheEmptyInputFrameAndEnds()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            object tunnel = NewTunnel($"tcp!127.0.0.1!{port}", true);
            await init.CloseAsync(0);
            int nullfd = await init.OpenAsync("/dev/null", NinePConstants.OREAD);
            if (nullfd != 0)
            {
                await init.DupAsync(nullfd, 0);
                await init.CloseAsync(nullfd);
            }

            Task running = TaskOf(tunnel, "RunAsync");
            using TcpClient peer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(2));
            await running.WaitAsync(TimeSpan.FromSeconds(2));
            byte[] frame = new byte[12];
            await peer.GetStream().ReadExactlyAsync(frame).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal((0u, 0u, 0u), (U32(frame, 0), U32(frame, 4), U32(frame, 8)));
            Assert.True(Get<bool>(tunnel, "done"));
            await TaskOf(tunnel, "CloseNetAsync");
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact(Timeout = 30000)]
    public async Task RunAsyncReconnectsClosesAndCarriesClientFrames()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            (int stdinRead, int stdinWrite) = await init.PipeAsync();
            await init.DupAsync(stdinRead, 0);
            await init.CloseAsync(stdinRead);
            object tunnel = NewTunnel($"tcp!127.0.0.1!{port}", true);
            Task running = TaskOf(tunnel, "RunAsync");
            using TcpClient first = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(2));
            await Task.Delay(1200);
            await init.WriteAsync(stdinWrite, "hi\n"u8.ToArray());
            byte[] dataFrame = await ReadStreamAsync(first.GetStream(), 15);
            Assert.Equal((3u, 0u, 0u), (U32(dataFrame, 0), U32(dataFrame, 4), U32(dataFrame, 8)));
            Assert.Equal("hi\n", Encoding.ASCII.GetString(dataFrame, 12, 3));
            first.Close();

            using TcpClient second = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(4));
            byte[] replay = await ReadStreamAsync(second.GetStream(), 15);
            Assert.Equal((3u, 0u, 0u), (U32(replay, 0), U32(replay, 4), U32(replay, 8)));
            Assert.Equal("hi\n", Encoding.ASCII.GetString(replay, 12, 3));
            await init.CloseAsync(stdinWrite);
            byte[] endFrame = await ReadStreamAsync(second.GetStream(), 12);
            Assert.Equal((0u, 1u, 0u), (U32(endFrame, 0), U32(endFrame, 4), U32(endFrame, 8)));
            await running.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(Get<bool>(tunnel, "done"));
            Set(tunnel, "done", true);
            await TaskOf(tunnel, "CloseNetAsync");
        }
        finally
        {
            listener.Stop();
        }
    }

    private static object NewBuf(int length, uint message, byte[] data)
    {
        object buf = Activator.CreateInstance(BufType, nonPublic: true)!;
        byte[] storage = (byte[])BufType.GetProperty("Data")!.GetValue(buf)!;
        data.CopyTo(storage, 0);
        BufType.GetProperty("Length")!.SetValue(buf, length);
        BufType.GetProperty("Message")!.SetValue(buf, message);
        return buf;
    }

    private static uint GetBufMessage(object buf)
        => (uint)BufType.GetProperty("Message")!.GetValue(buf)!;

    private static T Get<T>(object target, string field)
        => (T)TunnelType.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    private static void Set(object target, string field, object value)
        => TunnelType.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static int QueueCount(object target)
    {
        object queue = TunnelType.GetField("unacked", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;
        return (int)queue.GetType().GetProperty("Count")!.GetValue(queue)!;
    }

    private static Task TaskOf(object target, string method, params object?[] args)
        => (Task)TunnelType.GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(target, args)!;

    private static async Task<bool> BoolOf(object target, string method, params object?[] args)
        => await (Task<bool>)TunnelType.GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(target, args)!;

    private static byte[] Frame(uint count, uint message, uint acked, byte[]? data = null)
    {
        byte[] frame = new byte[12 + (data?.Length ?? 0)];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, count);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), message);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(8), acked);
        data?.CopyTo(frame, 12);
        return frame;
    }

    private static uint U32(byte[] bytes, int offset)
        => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));

    private static async Task<byte[]> ReadStreamAsync(Stream stream, int count)
    {
        byte[] data = new byte[count];
        await stream.ReadExactlyAsync(data).AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        return data;
    }

    private object NewTunnel(string address = "", bool client = true)
        => Activator.CreateInstance(TunnelType, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, [init, address, client, 24 * 3600, false], null)!;

    private Task FromNetTask(object target, CancellationToken token)
        => (Task)TunnelType.GetMethod("FromNetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(target, [token])!;

    private Task<bool> ReadExactTask(object target, int fd, byte[] buffer)
    {
        MethodInfo method = TunnelType.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == "ReadExactAsync" && candidate.GetParameters()[1].ParameterType == typeof(byte[]));
        return (Task<bool>)method.Invoke(target, [fd, buffer, CancellationToken.None])!;
    }

    private object? TakeEmpty(object tunnel)
    {
        object empty = TunnelType.GetField("empty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tunnel)!;
        object reader = empty.GetType().GetProperty("Reader")!.GetValue(empty)!;
        MethodInfo tryRead = reader.GetType().GetMethod("TryRead")!;
        object?[] args = [null];
        return (bool)tryRead.Invoke(reader, args)! ? args[0] : null;
    }

    private void DrainEmpty(object tunnel)
    {
        while (TakeEmpty(tunnel) is not null)
        {
        }
    }

    private async Task<byte[]> ReadExactAsync(int fd, int count)
    {
        var data = new List<byte>();
        while (data.Count < count)
        {
            ReadOnlyMemory<byte> read = await init.ReadAsync(fd, count - data.Count);
            if (read.IsEmpty)
            {
                throw new IOException("short read");
            }

            data.AddRange(read.ToArray());
        }

        return [.. data];
    }
}
