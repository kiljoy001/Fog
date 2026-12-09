using DisVM;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;
using NinePSharp.Fog.Kernel;
using Xunit;

namespace NinePSharp.Fog.Dis.Tests;

// Dis.md, "A program is a process": a module the loader cannot read fails exec with "exec header
// invalid", whatever its bytes are, and only Dis's two magic words are Dis.
public sealed class DisLoaderPropertyTests
{
    private static readonly byte[] XMagic = [0xc0, 0x0c, 0x80, 0x30];
    private static readonly byte[] SMagic = [0xc0, 0x0e, 0x17, 0x22];

    private static byte[] Echo => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "echo.dis"));

    // Every fixture compiled by both limbos, as its name records: DetectWordSize must agree with the
    // compiler, and Load and the loader must run it as that size.
    public static IEnumerable<object[]> SizedFixtures()
        => Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures"), "*.dis")
            .Where(path => path.EndsWith(".32.dis", StringComparison.Ordinal) || path.EndsWith(".64.dis", StringComparison.Ordinal))
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => new object[]
            {
                Path.GetFileName(path),
                path.EndsWith(".32.dis", StringComparison.Ordinal) ? WordSize.Bits32 : WordSize.Bits64,
            });

    [Property(MaxTest = 2000)]
    public void AnyImageAfterAMagicWordIsACommandOrAnInvalidHeader(bool signed, byte[] rest)
    {
        byte[] image = [.. signed ? SMagic : XMagic, .. rest];
        AssertParsesOrRefuses(image);
    }

    // Damage to a real module, a byte changed or the image cut, is where a parser's bounds give.
    [Property(MaxTest = 2000)]
    public Property AnyDamageToARealModuleIsACommandOrAnInvalidHeader()
        => Prop.ForAll(Gen.Choose(0, 492).ToArbitrary(), Gen.Choose(0, 255).ToArbitrary(), Gen.Choose(4, 493).ToArbitrary(), (at, value, length) =>
        {
            byte[] image = Echo;
            image[at % image.Length] = (byte)value;
            AssertParsesOrRefuses(image[..Math.Min(length, image.Length)]);
        });

    [Property]
    public bool OnlyTheTwoMagicWordsAreDis(byte[] header)
        => DisLoader.IsDis(header) == (header.AsSpan().StartsWith(XMagic) || header.AsSpan().StartsWith(SMagic));

    // A header that is not Dis is left to the next loader: no program, and the file is not read
    // (the path names nothing, so reading it would fail).
    [Property(MaxTest = 500)]
    public bool AnyOtherHeaderIsLeftToTheNextLoader(byte[] header)
    {
        if (DisLoader.IsDis(header))
        {
            return true;
        }

        Process init = FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync().GetAwaiter().GetResult();
        return new DisLoader().LoadAsync(init, "/no/such/file", header).AsTask().GetAwaiter().GetResult() is null;
    }

    [Fact]
    public void EchoIsACommand() => Assert.Equal("Echo", DisLoader.Parse(Echo, "/bin/echo").Name);

    // A command module may export more than init; only init has to be the entry.
    [Fact]
    public void ACommandWithAnotherExportIsACommand()
    {
        byte[] image = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "twoexports.64.dis"));
        DisModule module = DisLoader.Parse(image, "/bin/twoexports");
        Assert.Contains(module.ExternalLinks, link => link.Name == "other");
        Assert.Equal("TwoExports", module.Name);
    }

    // Every fixture compiled by both limbos, as its name records: DetectWordSize must agree with the
    // compiler, and Load and the loader must run it as that size.
    [Theory]
    [MemberData(nameof(SizedFixtures))]
    public void DetectWordSizeAgreesWithTheCompiler(string name, WordSize expected)
    {
        byte[] image = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
        Assert.Equal(expected, DisModule.DetectWordSize(image));
        Assert.Equal(expected, DisModule.Load(image, expected, name).WordSize);
        Assert.Equal(expected, DisLoader.Parse(image, "/bin/" + name).WordSize);
    }

    private static void AssertParsesOrRefuses(byte[] image)
    {
        try
        {
            DisLoader.Parse(image, "/bin/x");
        }
        catch (SyscallException error)
        {
            Assert.Equal("exec header invalid", error.Message);
        }
    }
}
