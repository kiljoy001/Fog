using System.Buffers.Binary;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using NinePSharp.Client;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using NinePSharp.Messages;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class WasmNinePServerTests
{
    [Fact(Timeout = 15000)]
    public async Task ARequestAfterReapIsFenced()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);
        await init.CloseAsync(fd);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint file = client.GetNextFid();
        await client.WalkAsync(root, file, ["tmp", "f"]);
        await client.OpenAsync(file, NinePConstants.ORDWR);

        await init.ReapAsync("kill");

        NinePException error = await Assert.ThrowsAsync<NinePException>(async () => await client.WriteAsync(file, 0, "x"u8.ToArray()));
        Assert.Equal("kill", error.Message);
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task ADelayedReadFinishingAfterReapDoesNotReachTheGuest()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var (input, toInput) = await init.PipeAsync();
        await init.DupAsync(input, 0);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint inputFid = client.GetNextFid();
        await client.WalkAsync(root, inputFid, ["stdin"]);
        await client.OpenAsync(inputFid, NinePConstants.OREAD);
        Task<Rread> delayed = client.ReadAsync(inputFid, 0, 1);

        await init.ReapAsync("kill");
        await init.WriteAsync(toInput, "x"u8.ToArray());

        await Assert.ThrowsAsync<NinePException>(async () => await delayed);
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task ANewGenerationDoesNotSeeAnOldFid()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient first, Task serving) = await ConnectAsync(init, "one");
        uint root = first.GetNextFid();
        await first.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        await init.ReapAsync("kill");
        first.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
        Process nextInit = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient second, Task next) = await ConnectAsync(nextInit, "two");
        uint secondRoot = second.GetNextFid();
        await second.AttachAsync(secondRoot, NinePConstants.NoFid, "none", "two");

        await Assert.ThrowsAsync<NinePException>(async () => await second.ClunkAsync(100));
        NinePException error = await Assert.ThrowsAsync<NinePException>(async () => await second.ClunkAsync(101));
        Assert.Equal("bad fid", error.Message);
        second.Dispose();
        await next.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task AReapedSameProcessGenerationRefusesOldFids()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient first, Task serving) = await ConnectAsync(init, "one");
        uint root = first.GetNextFid();
        await first.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint old = first.GetNextFid();
        await first.WalkAsync(root, old, ["tmp"]);
        await init.ReapAsync("kill");
        first.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<NinePException>(async () => await ConnectAsync(init, "two"));
    }

    [Fact(Timeout = 15000)]
    public async Task ClunkClosesTheProcessDescriptorOnce()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);
        await init.CloseAsync(fd);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint file = client.GetNextFid();
        await client.WalkAsync(root, file, ["tmp", "f"]);
        int before = await OpenDescriptorsAsync(init);
        await client.OpenAsync(file, NinePConstants.ORDWR);
        Assert.Equal(before + 1, await OpenDescriptorsAsync(init));
        await client.ClunkAsync(file);
        Assert.Equal(before, await OpenDescriptorsAsync(init));
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task TheHelperMeterEndsAProcessThatCallsTooOften()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient client, Task serving) = await ConnectAsync(init, "one", new WasmLimits(HostCalls: 2));
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        await Assert.ThrowsAsync<NinePException>(async () => await client.WalkAsync(root, 100, ["tmp"]));
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task ServingEndClosesOpenFids()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);
        await init.CloseAsync(fd);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint file = client.GetNextFid();
        await client.WalkAsync(root, file, ["tmp", "f"]);
        int before = await OpenDescriptorsAsync(init);
        await client.OpenAsync(file, NinePConstants.ORDWR);

        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal(before, await OpenDescriptorsAsync(init));
    }

    [Fact(Timeout = 15000)]
    public async Task VersionKeepsTheSmallerMsizeAndCapsReads()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/tmp/big", NinePConstants.OWRITE, 0b110_110_110);
        await init.WriteAsync(fd, new byte[2000]);
        await init.CloseAsync(fd);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one", null, 1024);
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint file = client.GetNextFid();
        await client.WalkAsync(root, file, ["tmp", "big"]);
        await client.OpenAsync(file, NinePConstants.OREAD);

        Rread read = await client.ReadAsync(file, 0, 8192);

        Assert.Equal(1024, read.Data.Length);
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task ReadingASpecFileMetersBytes()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient client, Task serving) = await ConnectAsync(init, "one", new WasmLimits(IoBytes: 0));
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint spec = client.GetNextFid();
        await client.WalkAsync(root, spec, ["spec"]);
        await client.OpenAsync(spec, NinePConstants.OREAD);

        await Assert.ThrowsAsync<NinePException>(() => client.ReadAsync(spec, 0, 10));

        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task WritingAFileMetersBytes()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);
        await init.CloseAsync(fd);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one", new WasmLimits(IoBytes: 0));
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint file = client.GetNextFid();
        await client.WalkAsync(root, file, ["tmp", "f"]);
        await client.OpenAsync(file, NinePConstants.OWRITE);

        await Assert.ThrowsAsync<NinePException>(() => client.WriteAsync(file, 0, "x"u8.ToArray()));

        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task ReadingAStandardInputSpecialCapsAtMsize()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var (input, toInput) = await init.PipeAsync();
        await init.DupAsync(input, 0);
        (NinePClient client, Task serving) = await ConnectAsync(init, "one", null, 1024);
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint stdin = client.GetNextFid();
        await client.WalkAsync(root, stdin, ["stdin"]);
        await client.OpenAsync(stdin, NinePConstants.OREAD);
        Task writing = init.WriteAsync(toInput, new byte[2000]).AsTask();

        Rread read = await client.ReadAsync(stdin, 0, 8192);

        Assert.Equal(1024, read.Data.Length);
        await writing;
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task WalkFromASpecFileIsNotADirectory()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");
        uint spec = client.GetNextFid();
        await client.WalkAsync(root, spec, ["spec"]);

        NinePException error = await Assert.ThrowsAsync<NinePException>(
            () => client.WalkAsync(spec, client.GetNextFid(), ["x"]));

        Assert.Equal("not a directory", error.Message);
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task ASizeSixFrameFaultsServing()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (Socket client, Task serving) = await RawConnectAsync(init);
        try
        {
            await client.SendAsync(new byte[] { 6, 0, 0, 0, 0, 0 }, SocketFlags.None);
            await serving.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            client.Dispose();
        }
    }

    [Fact(Timeout = 15000)]
    public async Task ASizeSevenFrameIsAnswered()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (Socket client, Task serving) = await RawConnectAsync(init);
        try
        {
            await client.SendAsync(new byte[] { 7, 0, 0, 0, 0, 0, 0 }, SocketFlags.None);
            byte[] response = new byte[64];
            int got = await client.ReceiveAsync(response, SocketFlags.None).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(got > 0, "the size-seven frame was not answered");
            client.Dispose();
            await serving.WaitAsync(TimeSpan.FromSeconds(1));
        }
        finally
        {
            client.Dispose();
        }
    }

    [Fact(Timeout = 15000)]
    public async Task ASizeOneMebibyteFrameIsAnswered()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (Socket client, Task serving) = await RawConnectAsync(init);
        try
        {
            byte[] frame = new byte[1 << 20];
            BinaryPrimitives.WriteUInt32LittleEndian(frame, 1 << 20);
            await client.SendAsync(frame, SocketFlags.None);
            byte[] response = new byte[64];
            int got = await client.ReceiveAsync(response, SocketFlags.None).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(got > 0, "the one-mebibyte frame was not answered");
            client.Dispose();
            await serving.WaitAsync(TimeSpan.FromSeconds(1));
        }
        finally
        {
            client.Dispose();
        }
    }

    [Fact(Timeout = 15000)]
    public async Task AttachWithTheWrongTokenIsRefused()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();

        NinePException error = await Assert.ThrowsAsync<NinePException>(
            () => client.AttachAsync(root, NinePConstants.NoFid, "none", "wrong"));

        Assert.Equal("permission denied", error.Message);
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task AFuzzedRequestAfterReapSaysKill()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, [], "one", null);
        await init.ReapAsync("kill");
        byte[] frame = [0, 0, 0, 0, 0, 0, 0];

        var reply = await server.DispatchForFuzz(frame);

        Rerror error = Assert.IsType<Rerror>(reply);
        Assert.Equal("kill", error.Ename);
    }

    [Fact(Timeout = 15000)]
    public async Task AnUnsupportedMessageSaysUnsupported()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, [], "one", null);
        byte[] frame = [0, 0, 0, 0, 99, 0, 0];

        var reply = await server.DispatchForFuzz(frame);

        Rerror error = Assert.IsType<Rerror>(reply);
        Assert.Equal("unsupported message", error.Ename);
    }

    [Fact(Timeout = 15000)]
    public async Task StatReportsASpecAStreamAnOpenFileAndAWalkedPath()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int zero = await init.CreateAsync("/tmp/zero", NinePConstants.ORDWR, 0b110_110_110);
        if (zero != 0)
        {
            await init.DupAsync(zero, 0);
            await init.CloseAsync(zero);
        }

        await init.CloseAsync(await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110));
        (NinePClient client, Task serving) = await ConnectAsync(init, "one");
        uint root = client.GetNextFid();
        await client.AttachAsync(root, NinePConstants.NoFid, "none", "one");

        uint spec = client.GetNextFid();
        await client.WalkAsync(root, spec, ["spec"]);
        Stat specStat = (await client.StatAsync(spec)).Stat;
        Assert.Equal("spec", specStat.Name);
        Assert.Equal(1ul, specStat.Qid.Path);
        Assert.Equal("none", specStat.Uid);
        Assert.Equal("none", specStat.Gid);
        Assert.Equal("none", specStat.Muid);

        uint stdin = client.GetNextFid();
        await client.WalkAsync(root, stdin, ["stdin"]);
        Assert.Equal("zero", (await client.StatAsync(stdin)).Stat.Name);

        uint directory = client.GetNextFid();
        await client.WalkAsync(root, directory, ["tmp"]);
        Assert.Equal("tmp", (await client.StatAsync(directory)).Stat.Name);

        uint file = client.GetNextFid();
        await client.WalkAsync(root, file, ["tmp", "f"]);
        await client.OpenAsync(file, NinePConstants.ORDWR);
        Assert.Equal("f", (await client.StatAsync(file)).Stat.Name);

        Stat none = Process.NullDir;
        await client.WstatAsync(file, new Stat(0, none.Type, none.Dev, none.Qid, none.Mode, none.Atime, none.Mtime, none.Length, "g", none.Uid, none.Gid, none.Muid));
        Assert.Equal("g", (await init.StatAsync("/tmp/g")).Name);
        await Assert.ThrowsAsync<SyscallException>(() => init.StatAsync("/tmp/f").AsTask());
        await client.FlushAsync(0xFFFF);
        NinePException badStat = await Assert.ThrowsAsync<NinePException>(async () => await client.StatAsync(999));
        Assert.Equal("bad fid", badStat.Message);
        client.Dispose();
        await serving.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = 15000)]
    public async Task DispatchRefusesAnUnknownMessageAndAMalformedStat()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, [], "one");

        Assert.IsType<Rerror>(await server.DispatchForFuzz(Frame(0x7f)));
        Assert.IsType<Rerror>(await server.DispatchForFuzz(Frame((byte)MessageTypes.Tstat)));
    }

    [Fact(Timeout = 15000)]
    public async Task AShortHeaderEndsServingWithoutAReply()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        (Socket client, Task serving) = await RawConnectAsync(init);
        try
        {
            await client.SendAsync(new byte[] { 1, 2, 3 }, SocketFlags.None);
            client.Shutdown(SocketShutdown.Send);
            await serving.WaitAsync(TimeSpan.FromSeconds(2));
            byte[] response = new byte[8];
            Assert.Equal(0, await client.ReceiveAsync(response, SocketFlags.None).WaitAsync(TimeSpan.FromSeconds(2)));
        }
        finally
        {
            client.Dispose();
        }
    }

    [Fact(Timeout = 15000)]
    public async Task UnknownFidsAreRefusedByEveryFileOperation()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, [], "one");
        Stat stat = Process.NullDir;
        byte[][] frames =
        [
            Frame(MessageTypes.Twalk, 1, writer =>
            {
                writer.Write(99u);
                writer.Write(100u);
                writer.Write((ushort)0);
            }),
            Frame(MessageTypes.Topen, 2, writer =>
            {
                writer.Write(99u);
                writer.Write((byte)NinePConstants.OREAD);
            }),
            Frame(MessageTypes.Tcreate, 3, writer =>
            {
                writer.Write(99u);
                WriteString(writer, "x");
                writer.Write(0b110_110_110u);
                writer.Write((uint)NinePConstants.OWRITE);
            }),
            Frame(MessageTypes.Tread, 4, writer =>
            {
                writer.Write(99u);
                writer.Write(0ul);
                writer.Write(4u);
            }),
            Frame(MessageTypes.Twrite, 5, writer =>
            {
                writer.Write(99u);
                writer.Write(0ul);
                writer.Write(1u);
                writer.Write((byte)'x');
            }),
            Frame(MessageTypes.Tclunk, 6, writer => writer.Write(99u)),
            Frame(MessageTypes.Tremove, 7, writer => writer.Write(99u)),
            Frame(MessageTypes.Tstat, 8, writer => writer.Write(99u)),
            Frame(MessageTypes.Twstat, 9, writer =>
            {
                writer.Write(99u);
                writer.Write(stat.Size);
                WriteStat(writer, stat);
            }),
        ];

        foreach (byte[] frame in frames)
        {
            Rerror error = Assert.IsType<Rerror>(await server.DispatchForFuzz(frame));
            Assert.Equal("bad fid", error.Ename);
        }
    }

    [Fact(Timeout = 15000)]
    public async Task UnopenedFilesRefuseReadAndWriteAndSpecRefusesWrite()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        await init.CloseAsync(await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110));
        var server = new WasmNinePServer(init, [], "one");
        await AttachAsync(server);
        Assert.IsType<Rwalk>(await server.DispatchForFuzz(Twalk(0, 1, ["tmp", "f"])));
        Assert.IsType<Rwalk>(await server.DispatchForFuzz(Twalk(0, 2, ["spec"])));
        byte[] read = Frame(MessageTypes.Tread, 2, writer =>
        {
            writer.Write(1u);
            writer.Write(0ul);
            writer.Write(4u);
        });
        byte[] write = Frame(MessageTypes.Twrite, 3, writer =>
        {
            writer.Write(1u);
            writer.Write(0ul);
            writer.Write(1u);
            writer.Write((byte)'x');
        });
        byte[] specWrite = Frame(MessageTypes.Twrite, 4, writer =>
        {
            writer.Write(2u);
            writer.Write(0ul);
            writer.Write(1u);
            writer.Write((byte)'x');
        });
        byte[] specRead = Frame(MessageTypes.Tread, 5, writer =>
        {
            writer.Write(2u);
            writer.Write(0ul);
            writer.Write(4u);
        });

        Assert.Equal("fd not open", Assert.IsType<Rerror>(await server.DispatchForFuzz(read)).Ename);
        Assert.Equal("fd not open", Assert.IsType<Rerror>(await server.DispatchForFuzz(write)).Ename);
        Assert.Equal("read only", Assert.IsType<Rerror>(await server.DispatchForFuzz(specWrite)).Ename);
        Assert.IsType<Rread>(await server.DispatchForFuzz(specRead));
    }

    [Fact(Timeout = 15000)]
    public async Task RemovingAnOpenFidClosesAndDeletesItsFile()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        await init.CloseAsync(await init.CreateAsync("/tmp/gone", NinePConstants.ORDWR, 0b110_110_110));
        var server = new WasmNinePServer(init, [], "one");
        await AttachAsync(server);
        Assert.IsType<Rwalk>(await server.DispatchForFuzz(Twalk(0, 1, ["tmp", "gone"])));
        int before = await DescriptorCountAsync(init);
        Assert.IsType<Ropen>(await server.DispatchForFuzz(Frame(MessageTypes.Topen, 2, writer =>
        {
            writer.Write(1u);
            writer.Write((byte)NinePConstants.ORDWR);
        })));
        Assert.Equal(before + 1, await DescriptorCountAsync(init));

        byte[] remove = Frame(MessageTypes.Tremove, 3, writer => writer.Write(1u));
        Assert.IsType<Rremove>(await server.DispatchForFuzz(remove));

        Assert.Equal(before, await DescriptorCountAsync(init));
        await Assert.ThrowsAsync<SyscallException>(() => init.StatAsync("/tmp/gone").AsTask());
        Assert.Equal("bad fid", Assert.IsType<Rerror>(await server.DispatchForFuzz(remove)).Ename);
    }

    private static async Task AttachAsync(WasmNinePServer server)
    {
        var reply = await server.DispatchForFuzz(Frame(MessageTypes.Tattach, 1, writer =>
        {
            writer.Write(0u);
            writer.Write(uint.MaxValue);
            WriteString(writer, "none");
            WriteString(writer, "one");
        }));
        Assert.IsType<Rattach>(reply);
    }

    private static byte[] Twalk(uint fid, uint newFid, params string[] names)
        => Frame(MessageTypes.Twalk, 2, writer =>
        {
            writer.Write(fid);
            writer.Write(newFid);
            writer.Write((ushort)names.Length);
            foreach (string name in names)
            {
                WriteString(writer, name);
            }
        });

    private static byte[] Frame(MessageTypes type, ushort tag, Action<BinaryWriter> body)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(0u);
            writer.Write((byte)type);
            writer.Write(tag);
            body(writer);
        }

        byte[] bytes = stream.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)bytes.Length);
        return bytes;
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }

    private static void WriteStat(BinaryWriter writer, Stat stat)
    {
        byte[] bytes = new byte[stat.Size];
        int offset = 0;
        stat.WriteTo(bytes, ref offset);
        writer.Write(bytes);
    }

    private static async Task<int> DescriptorCountAsync(Process init)
    {
        int fd = await init.OpenAsync("/fd", NinePConstants.OREAD);
        try
        {
            return (await init.DirReadAsync(fd)).Count(entry => !entry.Name.EndsWith("ctl", StringComparison.Ordinal));
        }
        finally
        {
            await init.CloseAsync(fd);
        }
    }

    private static byte[] Frame(byte type)
    {
        byte[] frame = new byte[7];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, 7);
        frame[4] = type;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(5), 1);
        return frame;
    }

    private static async Task<(Socket Client, Task Serving)> RawConnectAsync(Process init)
    {
        int[] pair = Pair();
        var server = new WasmNinePServer(init, [], "one", null);
        var parent = new Socket(new SafeSocketHandle((IntPtr)pair[0], ownsHandle: true));
        var stream = new NetworkStream(parent, ownsSocket: false);
        Task serving = ServeAndCloseAsync(server, stream, parent);
        var client = new Socket(new SafeSocketHandle((IntPtr)pair[1], ownsHandle: true));
        return (client, serving);
    }

    private static async Task ServeAndCloseAsync(WasmNinePServer server, NetworkStream stream, Socket parent)
    {
        try
        {
            await server.ServeAsync(stream, CancellationToken.None);
        }
        finally
        {
            await stream.DisposeAsync();
            parent.Dispose();
        }
    }

    private static async Task<int> OpenDescriptorsAsync(Process init)
    {
        int listing = await init.OpenAsync("/fd", NinePConstants.OREAD);
        try
        {
            return (await init.DirReadAsync(listing)).Count(entry => !entry.Name.EndsWith("ctl", StringComparison.Ordinal));
        }
        finally
        {
            await init.CloseAsync(listing);
        }
    }

    private static async Task<(NinePClient Client, Task Serving)> ConnectAsync(Process init, string token)
        => await ConnectAsync(init, token, null);

    private static async Task<(NinePClient Client, Task Serving)> ConnectAsync(Process init, string token, WasmLimits? limits, int msize = 8192)
    {
        int[] pair = Pair();
        var handle = new SafeSocketHandle((IntPtr)pair[0], ownsHandle: true);
        var parent = new Socket(handle);
        var stream = new NetworkStream(parent, ownsSocket: false);
        var server = new WasmNinePServer(init, [], token, limits);
        Task serving = server.ServeAsync(stream, CancellationToken.None);
        var client = new NinePClient(new NetworkStream(new Socket(new SafeSocketHandle((IntPtr)pair[1], ownsHandle: true)), ownsSocket: true));
        await client.VersionAsync((uint)msize, NinePConstants.VersionString9p);
        return (client, serving);
    }

    private static int[] Pair()
    {
        int[] pair = new int[2];
        if (SocketPair(1, 1, 0, pair) != 0)
        {
            throw new InvalidOperationException("socketpair");
        }

        return pair;
    }

    [DllImport("libc", EntryPoint = "socketpair", SetLastError = true)]
    private static extern int SocketPair(int domain, int type, int protocol, int[] pair);
}
