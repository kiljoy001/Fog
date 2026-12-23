using System.Buffers.Binary;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using NinePSharp.Messages;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

/// <summary>The Rwalk qid list and the virtual paths it exposes are the server's wire contract.</summary>
public sealed class WasmNinePQidTests
{
    [Fact]
    public async Task ASpecWalkReturnsItsFileQidAndZeroNamesKeepIt()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, [], "one", null);
        await AttachAsync(server);
        uint spec = 1;
        Rwalk walk = Assert.IsType<Rwalk>(await server.DispatchForFuzz(Twalk(0, spec, "spec")));
        Assert.Single(walk.Wqid);
        Assert.Equal(QidType.QTFILE, walk.Wqid[0].Type);
        Assert.Equal(1ul, walk.Wqid[0].Path);

        Rwalk same = Assert.IsType<Rwalk>(await server.DispatchForFuzz(Twalk(spec, 2)));
        Assert.Empty(same.Wqid);
        Ropen opened = Assert.IsType<Ropen>(await server.DispatchForFuzz(Topen(spec)));
        Assert.Equal(QidType.QTFILE, opened.Qid.Type);
        Assert.Equal(1ul, opened.Qid.Path);
        Ropen sameOpened = Assert.IsType<Ropen>(await server.DispatchForFuzz(Topen(2)));
        Assert.Equal(QidType.QTFILE, sameOpened.Qid.Type);
        Assert.Equal(1ul, sameOpened.Qid.Path);
    }

    [Fact]
    public async Task TheStandardStreamsReturnTheirDistinctQids()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, [], "one", null);
        await AttachAsync(server);
        string[] names = ["stdin", "stdout", "stderr"];
        for (int i = 0; i < names.Length; i++)
        {
            Rwalk walk = Assert.IsType<Rwalk>(await server.DispatchForFuzz(Twalk(0, (uint)(i + 1), names[i])));
            Assert.Single(walk.Wqid);
            Assert.Equal(QidType.QTFILE, walk.Wqid[0].Type);
            Assert.Equal((ulong)(100 + i), walk.Wqid[0].Path);
        }
    }

    [Fact]
    public async Task ARealWalkReturnsDirectoryThenFileQids()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        int fd = await init.CreateAsync("/tmp/f", NinePConstants.ORDWR, 0b110_110_110);
        await init.CloseAsync(fd);
        var server = new WasmNinePServer(init, [], "one", null);
        await AttachAsync(server);

        Rwalk walk = Assert.IsType<Rwalk>(await server.DispatchForFuzz(Twalk(0, 1, "tmp", "f")));

        Stat directory = await init.StatAsync("/tmp");
        Stat file = await init.StatAsync("/tmp/f");
        Assert.Equal(2, walk.Wqid.Length);
        Assert.Equal(directory.Qid.Type, walk.Wqid[0].Type);
        Assert.Equal(directory.Qid.Path, walk.Wqid[0].Path);
        Assert.Equal(file.Qid.Type, walk.Wqid[1].Type);
        Assert.Equal(file.Qid.Path, walk.Wqid[1].Path);
    }

    [Fact]
    public async Task CreatingUnderASpecOrSpecialFidUsesItsVirtualPath()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, [], "one", null);
        await AttachAsync(server);
        await server.DispatchForFuzz(Twalk(0, 1, "spec"));
        await server.DispatchForFuzz(Twalk(0, 2, "stdout"));
        string specName = "tmp/qid-spec-" + Guid.NewGuid().ToString("N");
        string streamName = "tmp/qid-stream-" + Guid.NewGuid().ToString("N");

        var specReply = await server.DispatchForFuzz(Tcreate(1, specName));
        var streamReply = await server.DispatchForFuzz(Tcreate(2, streamName));

        Assert.IsType<Rerror>(specReply);
        Assert.IsType<Rerror>(streamReply);
        await Assert.ThrowsAsync<SyscallException>(() => init.StatAsync("/" + specName).AsTask());
        await Assert.ThrowsAsync<SyscallException>(() => init.StatAsync("/" + streamName).AsTask());
    }

    [Fact]
    public async Task SpecialFidsUseAbsolutePathsForCreate()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        await init.CloseAsync(await init.CreateAsync("/tmp/stdout", NinePConstants.OREAD, (uint)NinePConstants.FileMode9P.DMDIR | 0b111_111_111));
        await init.ChdirAsync("/tmp");
        var server = new WasmNinePServer(init, [], "one", null);
        await AttachAsync(server);
        await server.DispatchForFuzz(Twalk(0, 1, "stdout"));

        var reply = await server.DispatchForFuzz(Tcreate(1, "made"));

        Assert.IsType<Rerror>(reply);
        await Assert.ThrowsAsync<SyscallException>(() => init.StatAsync("/tmp/stdout/made").AsTask());
    }

    [Fact]
    public async Task CreatingUnderARealDirectoryUsesASlash()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, [], "one", null);
        await AttachAsync(server);
        await server.DispatchForFuzz(Twalk(0, 1, "tmp"));
        string name = "qid-new-" + Guid.NewGuid().ToString("N");
        int before = await DescriptorCountAsync(init);

        var reply = await server.DispatchForFuzz(Tcreate(1, name));

        Assert.IsType<Rcreate>(reply);
        Stat stat = await init.StatAsync("/tmp/" + name);
        Assert.True((stat.Qid.Type & QidType.QTDIR) == 0);
        Assert.Equal(before + 1, await DescriptorCountAsync(init));
        var clunk = await server.DispatchForFuzz(Tclunk(1));
        Assert.IsType<Rclunk>(clunk);
        Assert.Equal(before, await DescriptorCountAsync(init));
    }

    [Fact]
    public async Task ReadingASpecAtOffsetsClampsToItsLength()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, "abcdef"u8.ToArray(), "one", null);
        await AttachAsync(server);
        Assert.IsType<Rwalk>(await server.DispatchForFuzz(Twalk(0, 1, "spec")));
        Assert.IsType<Ropen>(await server.DispatchForFuzz(Topen(1)));

        Rread middle = Assert.IsType<Rread>(await server.DispatchForFuzz(Tread(1, 2, 2)));
        Rread tail = Assert.IsType<Rread>(await server.DispatchForFuzz(Tread(1, 4, 10)));
        Rread past = Assert.IsType<Rread>(await server.DispatchForFuzz(Tread(1, 100, 10)));
        Rread all = Assert.IsType<Rread>(await server.DispatchForFuzz(Tread(1, 0, 100)));

        Assert.Equal("cd", Encoding.ASCII.GetString(middle.Data.Span));
        Assert.Equal("ef", Encoding.ASCII.GetString(tail.Data.Span));
        Assert.True(past.Data.IsEmpty);
        Assert.Equal("abcdef", Encoding.ASCII.GetString(all.Data.Span));
    }

    [Fact]
    public async Task CreatingUnderAnUnknownFidSaysBadFid()
    {
        Process init = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();
        var server = new WasmNinePServer(init, [], "one", null);
        await AttachAsync(server);

        var reply = await server.DispatchForFuzz(Tcreate(99, "x"));

        Rerror error = Assert.IsType<Rerror>(reply);
        Assert.Equal("bad fid", error.Ename);
    }

    private static async Task AttachAsync(WasmNinePServer server)
    {
        var reply = await server.DispatchForFuzz(Frame(
            MessageTypes.Tattach,
            1,
            writer =>
            {
                writer.Write(0u);
                writer.Write(uint.MaxValue);
                WriteString(writer, "none");
                WriteString(writer, "one");
            }));
        Assert.IsType<Rattach>(reply);
    }

    private static byte[] Twalk(uint fid, uint newFid, params string[] names)
        => Frame(
            MessageTypes.Twalk,
            2,
            writer =>
            {
                writer.Write(fid);
                writer.Write(newFid);
                writer.Write((ushort)names.Length);
                foreach (string name in names)
                {
                    WriteString(writer, name);
                }
            });

    private static byte[] Topen(uint fid)
        => Frame(
            MessageTypes.Topen,
            3,
            writer =>
            {
                writer.Write(fid);
                writer.Write((byte)NinePConstants.OREAD);
            });

    private static byte[] Tread(uint fid, ulong offset, uint count)
        => Frame(
            MessageTypes.Tread,
            6,
            writer =>
            {
                writer.Write(fid);
                writer.Write(offset);
                writer.Write(count);
            });

    private static byte[] Tcreate(uint fid, string name)
        => Frame(
            MessageTypes.Tcreate,
            4,
            writer =>
            {
                writer.Write(fid);
                WriteString(writer, name);
                writer.Write(0b110_110_110u);
                writer.Write((uint)NinePConstants.OWRITE);
            });

    private static byte[] Tclunk(uint fid)
        => Frame(
            MessageTypes.Tclunk,
            5,
            writer => writer.Write(fid));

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
}
