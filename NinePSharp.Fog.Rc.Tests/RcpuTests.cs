using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using NinePSharp.Constants;
using NinePSharp.Fog.Client;
using NinePSharp.Fog.Rc.Tests.Support;
using NinePSharp.Interfaces;
using NinePSharp.Messages;
using NinePSharp.Server;
using Xunit;

namespace NinePSharp.Fog.Rc.Tests;

// fog's rconnect address, rc words and working directory: what it dials, how it quotes what it
// sends rc, and where the session starts.
public sealed class RcpuTests
{
    // A bare host takes the service given, host!port its port, and net!host!port a network of tcp
    // or net; rcpu and ticket are named ports, any other a number.
    [Theory]
    [InlineData("fog", "rcpu", "fog", 17019)]
    [InlineData("fog", "ticket", "fog", 567)]
    [InlineData("fog!ticket", "rcpu", "fog", 567)]
    [InlineData("fog!564", "rcpu", "fog", 564)]
    [InlineData("tcp!fog!rcpu", "ticket", "fog", 17019)]
    [InlineData("net!fog!17010", "rcpu", "fog", 17010)]
    public void AddressGivesTheHostAndPort(string address, string service, string host, int port)
        => Assert.Equal((host, port), Rcpu.Address(address, service));

    [Theory]
    [InlineData("il!fog!rcpu", "bad network il")]
    [InlineData("a!b!c!d", "bad address a!b!c!d")]
    [InlineData("fog!nonesuch", "bad service nonesuch")]
    public void AddressRefusesWhatItCannotDial(string address, string error)
        => Assert.Equal(error, Assert.Throws<FormatException>(() => Rcpu.Address(address, "rcpu")).Message);

    // rcpu's options: -u, -h and -c, -c taking the rest, and fog's -b, which takes no value; $cpu the
    // host when -h is not given; and none at all, an unknown one, one without its value, a word after
    // them or no host, a usage error.
    [Theory]
    [InlineData("-h tcp!x!1 -u bob -c ls -l", "bob tcp!x!1 ls,-l seeded")]
    [InlineData("-u bob", "bob tcp!fog!17019  seeded")]
    [InlineData("-c echo", "glenda tcp!fog!17019 echo seeded")]
    [InlineData("", "glenda tcp!fog!17019  seeded")]
    [InlineData("-b", "glenda tcp!fog!17019  blank")]
    [InlineData("-b -u bob -c -b", "bob tcp!fog!17019 -b blank")]
    [InlineData("-u bob -b", "bob tcp!fog!17019  blank")]
    [InlineData("-h", null)]
    [InlineData("-x y", null)]
    [InlineData("-u bob extra", null)]
    [InlineData("-b extra", null)]
    public void ArgumentsAreRcpusOptions(string args, string? given)
    {
        (string User, string Host, string[] Cmd, bool Blank)? parsed = Rcpu.Arguments(args.Length == 0 ? [] : args.Split(' '), Local(_ => "tcp!fog!17019"));
        Assert.Equal(given, parsed is { } p ? $"{p.User} {p.Host} {string.Join(',', p.Cmd)} {(p.Blank ? "blank" : "seeded")}" : null);
    }

    [Fact]
    public void WithNoHostAndNoCpuThereIsNoCall() => Assert.Null(Rcpu.Arguments(["-u", "bob"], Local(_ => null)));

    // pwrd's quoting: an empty word, or one with a blank, a control character or a character rc
    // gives a meaning, in quotes with each quote doubled; any other as it is, runes past ASCII too.
    [Theory]
    [InlineData("", "''")]
    [InlineData("plain", "plain")]
    [InlineData("two words", "'two words'")]
    [InlineData("it's", "'it''s'")]
    [InlineData("a\tb", "'a\tb'")]
    [InlineData("a=b", "'a=b'")]
    [InlineData("$x", "'$x'")]
    [InlineData("héllo", "héllo")]
    [InlineData("a!b", "a!b")]
    public void WordQuotesAsPwrdDoes(string word, string quoted) => Assert.Equal(quoted, Rcpu.Word(word));

    [Fact]
    public void ScriptSetsDirAndCmdAsPvarDoes()
    {
        Assert.StartsWith("dir=/x\ncmd=()\nfn server {", Rcpu.Script("/x", []), StringComparison.Ordinal);
        Assert.StartsWith("dir='/a b'\ncmd=ls\n", Rcpu.Script("/a b", ["ls"]), StringComparison.Ordinal);
        Assert.StartsWith("dir=/\ncmd=(echo 'two words')\n", Rcpu.Script("/", ["echo", "two words"]), StringComparison.Ordinal);
        Assert.EndsWith("\t}\n}\nserver\n", Rcpu.Script("/", []), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSessionStartsAtTheRootOfItsScratchFork()
        => Assert.StartsWith("dir=/mnt/term/root\n", Rcpu.Script(Rcpu.Directory, []), StringComparison.Ordinal);

    // A host whose 9P stops making sense, here with a message shorter than its header, is no longer
    // served, though the call has not ended: the session is closed, and a read fog was waiting on
    // for it, of its standard input, is given up.
    [Fact]
    public async Task AReadIsGivenUpWhenTheHostsMessagesStopMakingSense()
    {
        var input = new WaitingStream();
        using var scratch = new TempScratch();
        var export = new Export(Local(_ => null, input: input), await scratch.ForkAsync(), CancellationToken.None);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var host = new TcpClient();
        await host.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        using TcpClient call = await listener.AcceptTcpClientAsync();
        Task served = new NinePConnectionProcessor(NullLogger.Instance, export).ProcessStreamAsync(call.GetStream(), null, new NinePConnectionProcessor.ClientSession(), CancellationToken.None);
        NetworkStream h = host.GetStream();
        foreach (ISerializable t in new ISerializable[]
        {
            new Tversion(NinePConstants.NoTag, 8192, "9P2000"),
            new Tattach(1, 0, NinePConstants.NoFid, "glenda", string.Empty),
            new Twalk(2, 0, 1, ["fd", "10"]),
            new Topen(3, 1, NinePConstants.OREAD),
        })
        {
            await SendAsync(h, t);
            Assert.NotEqual((byte)MessageTypes.Rerror, (await ReplyAsync(h))[4]);
        }

        await SendAsync(h, new Tread(4, 1, 0, 8192));
        await input.Reading.WaitAsync(TimeSpan.FromSeconds(30));
        byte[] runt = new byte[NinePConstants.HeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(runt, 3);
        await h.WriteAsync(runt);
        await input.GivenUp.WaitAsync(TimeSpan.FromSeconds(30));
        await served.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static async Task SendAsync(Stream s, ISerializable message)
    {
        byte[] bytes = new byte[message.Size];
        message.WriteTo(bytes);
        await s.WriteAsync(bytes);
    }

    private static async Task<byte[]> ReplyAsync(Stream s)
    {
        byte[] size = new byte[4];
        await s.ReadExactlyAsync(size);
        byte[] reply = new byte[BinaryPrimitives.ReadUInt32LittleEndian(size)];
        size.CopyTo(reply, 0);
        await s.ReadExactlyAsync(reply.AsMemory(4));
        return reply;
    }

    private static Local Local(Func<string, string?> environment, string directory = "/", Stream? input = null) => new()
    {
        Input = input ?? Stream.Null,
        Output = Stream.Null,
        Error = Stream.Null,
        Directory = directory,
        Environment = environment,
        LoginName = "glenda",
        ReadPassword = (_, _) => ValueTask.FromResult<string?>(null),
        ReadConsole = _ => ValueTask.FromResult<string?>(null),
        WriteConsole = (_, _) => ValueTask.CompletedTask,
        Scratch = Path.Combine(Path.GetTempPath(), "never-opened.gefs"),
    };

    // Standard input with nothing to give: a read waits until it is given up.
    private sealed class WaitingStream : Stream
    {
        private readonly TaskCompletionSource reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource givenUp = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reading => reading.Task;

        public Task GivenUp => givenUp.Task;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            reading.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                givenUp.TrySetResult();
                throw;
            }

            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
