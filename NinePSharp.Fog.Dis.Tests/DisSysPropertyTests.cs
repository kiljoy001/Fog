using System.Text;
using DisVM;
using FsCheck;
using FsCheck.Xunit;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Dis.Tests;

// The two Dis ABIs' Sys->Dir round-trip, and read, seek and pread agree on the same bytes.
public sealed class DisSysPropertyTests
{
    [Property(MaxTest = 100)]
    public bool DirRoundTripsAt32Bits(int seed) => RoundTrip(WordSize.Bits32, seed);

    [Property(MaxTest = 100)]
    public bool DirRoundTripsAt64Bits(int seed) => RoundTrip(WordSize.Bits64, seed);

    // 9front's "error: 'name'" is given as Inferno's "'name' error", for any error and name. A name
    // that ends in ": " makes text that reads two ways, "e: 'n: '", which the last ": '" splits as
    // the error "e: 'n" naming nothing.
    [Property(MaxTest = 200)]
    public bool AKernelErrorNamingAFileIsInInfernosOrder(NonEmptyString error, NonEmptyString name)
    {
        string said = error.Get.Replace("'", string.Empty, StringComparison.Ordinal);
        string file = name.Get.Replace("'", string.Empty, StringComparison.Ordinal);
        return said.Length == 0 || file.EndsWith(": ", StringComparison.Ordinal)
            || DisSys.InfernoOrder($"{said}: '{file}'") == $"'{file}' {said}";
    }

    // A text naming no file at its end is given as it is.
    [Property(MaxTest = 200)]
    public bool AnErrorNamingNoFileIsUnchanged(NonEmptyString error)
        => error.Get.EndsWith('\'') || DisSys.InfernoOrder(error.Get) == error.Get;

    [Fact]
    public void InfernosOrderIsWhatShsNonexistentReads()
    {
        Assert.Equal("'/tmp/g' file does not exist", DisSys.InfernoOrder("file does not exist: '/tmp/g'"));
        Assert.Equal("'#I' mount/attach disallowed", DisSys.InfernoOrder("mount/attach disallowed: '#I'"));
        Assert.Equal("bad directory format", DisSys.InfernoOrder("bad directory format"));
    }

    [Property(MaxTest = 20)]
    public bool ReadSeekAndPreadAgree(int seed)
    {
        var random = new Random(seed);
        byte[] data = new byte[random.Next(0, 32)];
        random.NextBytes(data);
        int seek = random.Next(0, data.Length + 1);
        int count = random.Next(0, data.Length + 3);
        int pread = random.Next(0, data.Length + 1);

        FogKernel kernel = FogKernel.InMemory(new Dictionary<string, ProgramMain>(), "glenda");
        Process process = kernel.BootAsync().GetAwaiter().GetResult();
        int fd = process.CreateAsync("/f", NinePConstants.ORDWR, 0b110_110_110).AsTask().GetAwaiter().GetResult();
        process.WriteAsync(fd, data).AsTask().GetAwaiter().GetResult();

        long at = process.SeekAsync(fd, seek, 0).AsTask().GetAwaiter().GetResult(); // SEEKSTART
        ReadOnlyMemory<byte> read = process.ReadAsync(fd, count).AsTask().GetAwaiter().GetResult();
        ReadOnlyMemory<byte> direct = process.PReadAsync(fd, count, pread).AsTask().GetAwaiter().GetResult();

        return at == seek
            && read.Span.SequenceEqual(data.AsSpan(seek, Math.Min(count, data.Length - seek)))
            && direct.Span.SequenceEqual(data.AsSpan(pread, Math.Min(count, data.Length - pread)));
    }

    [Fact]
    public void WriteNullZerosTheDirAndNilsItsStrings()
    {
        foreach (WordSize size in new[] { WordSize.Bits32, WordSize.Bits64 })
        {
            var vm = new DisVm(size, TextWriter.Null);
            int at = DisDir.Offset(vm.Layout, 0);
            int dirSize = DisDir.Size(vm.Layout);
            int w = vm.Layout.WordBytes;
            byte[] buffer = Enumerable.Repeat((byte)0xAA, at + dirSize).ToArray();
            DisDir.WriteNull(vm, buffer, at);
            for (int i = 0; i < 4; i++)
            {
                Assert.Equal(-1, vm.Layout.ReadHandle(buffer, at + (i * w)));
            }

            for (int i = 0; i < dirSize; i++)
            {
                if (i / w >= 4)
                {
                    Assert.Equal(0, buffer[at + i]);
                }
            }

            DisDir.Fields fields = DisDir.Read(vm, buffer, at);
            Assert.Equal(string.Empty, fields.Name);
            Assert.Equal(string.Empty, fields.Uid);
            Assert.Equal(string.Empty, fields.Gid);
            Assert.Equal(string.Empty, fields.Muid);
        }
    }

    private static bool RoundTrip(WordSize size, int seed)
    {
        var random = new Random(seed);
        var fields = new DisDir.Fields(
            Text(random, random.Next(0, 12)),
            Text(random, random.Next(0, 12)),
            Text(random, random.Next(0, 12)),
            Text(random, random.Next(0, 12)),
            (ulong)random.NextInt64(),
            unchecked((uint)random.NextInt64()),
            (uint)random.Next(0, 256),
            unchecked((uint)random.NextInt64()),
            unchecked((uint)random.NextInt64()),
            unchecked((uint)random.NextInt64()),
            (ulong)random.NextInt64(),
            (uint)random.Next(0, ushort.MaxValue + 1),
            unchecked((uint)random.NextInt64()));

        var vm = new DisVm(size, TextWriter.Null);
        int at = DisDir.Offset(vm.Layout, 0);
        byte[] buffer = new byte[at + DisDir.Size(vm.Layout)];
        DisDir.Write(vm, buffer, at, fields);
        DisDir.Fields read = DisDir.Read(vm, buffer, at);
        int statSize = 49 + new[] { fields.Name, fields.Uid, fields.Gid, fields.Muid }.Sum(Encoding.UTF8.GetByteCount);
        return DisDir.Size(vm.Layout) == (size == WordSize.Bits32 ? 64 : 104)
            && at == 8
            && DisDir.Align(36) == 40
            && DisDir.Align(72) == 72
            && DisDir.BigArgumentOffset(vm.Layout, vm.ArgumentOffset(1)) == (size == WordSize.Bits32 ? 40 : 72)
            && DisDir.BigArgumentOffset(vm.Layout, vm.ArgumentOffset(3)) == (size == WordSize.Bits32 ? 48 : 88)
            && DisDir.ToStat(read).Size == statSize
            && read == fields
            && DisDir.Of(DisDir.ToStat(read)) == fields;
    }

    private static string Text(Random random, int length)
        => new(Enumerable.Range(0, length).Select(_ => (char)random.Next(32, 127)).ToArray());
}
