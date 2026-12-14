using System.Buffers.Binary;
using System.Text;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using NinePSharp.Fog.Wasm.Tests.Support;
using Xunit;

namespace NinePSharp.Fog.Wasm.Tests;

public sealed class ComponentBinaryTests
{
    [Fact]
    public void AnAllowedImportAndRunExportAreValid()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:filesystem/types@0.2.12", "wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12")));

        ComponentProfile.Validate(image);
    }

    [Theory]
    [InlineData("wasi:http/outgoing-handler@0.2.12")]
    [InlineData("wasi:clocks/timezone@0.2.12")]
    [InlineData("wasi:filesystem/types@0.3.0")]
    [InlineData("wasi:io/streams@0.2.13")]
    [InlineData("example:unknown/interface@0.2.0")]
    public void AnUnlistedImportIsRefused(string name)
    {
        ComponentImage image = ComponentBinary.Read(Component(Strings(name, "wasi:cli/run@0.2.12"), Strings("wasi:cli/run@0.2.12")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void AComponentWithoutRunIsRefused()
    {
        ComponentImage image = ComponentBinary.Read(Component(Strings("wasi:cli/environment@0.2.0"), Strings("wasi:cli/environment@0.2.0")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void AnAdmissibleCoreModuleInsideAComponentPassesTheProfile()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:cli/run@0.2.12"), Strings("wasi:cli/run@0.2.12"), Fixture("component-core")));

        ComponentProfile.Validate(image);
    }

    [Fact]
    public void ACoreModuleWithAStartSectionIsRefused()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:cli/run@0.2.12"), Strings("wasi:cli/run@0.2.12"), Fixture("start-section")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void ACoreModuleImportingPreview1IsRefused()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:cli/run@0.2.12"), Strings("wasi:cli/run@0.2.12"), Fixture("hello")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void ACrossModuleImportWithoutAnAliasIsNotLinked()
    {
        byte[][] cores = [Fixture("component-link-a"), Fixture("component-link-b")];

        Assert.Throws<ComponentException>(() => ComponentModule.Load(ComponentFixture.WithCores(cores, alias: false)));
    }

    [Fact]
    public void ACoreInstanceAndAliasAreRead()
    {
        byte[] instance = [0, 0, 0, 0];
        byte[] alias = [0, 0, 0, 0, 3, 0, (byte)'a', (byte)'d', (byte)'d'];
        byte[] image = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00,
            .. Section(1, Fixture("component-link-a")), .. Section(2, instance),
            .. Section(6, alias), .. Section(11, Strings("wasi:cli/run@0.2.12"))];

        ComponentImage component = ComponentBinary.Read(image);

        Assert.Equal([0u], component.Instances);
        Assert.Equal([(0u, "add")], component.Aliases);
    }

    [Fact]
    public void AComponentStartSectionIsRefused()
    {
        ComponentImage image = ComponentBinary.Read([0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, .. Section(9, []), .. Section(11, Strings("wasi:cli/run@0.2.12"))]);

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void AnUnknownWasiNamespaceIsRefused()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:bogus/interface@0.2.12", "wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void NamesAreThePrintableRunsOfAtLeastFourCharacters()
    {
        byte[] payload = Encoding.ASCII.GetBytes("abcd\u0001efgh\u0001abc\u0001ab cd\u0001ef~gh\u0001abcd");

        ComponentImage image = ComponentBinary.Read([0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, .. Section(11, payload)]);

        Assert.Equal(["abcd", "efgh", "ab cd", "ef~gh", "abcd"], image.Names);
    }

    [Fact]
    public void APreambleOnlyImageHoldsNoSections()
    {
        ComponentImage image = ComponentBinary.Read([0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00]);

        Assert.Empty(image.Sections);
        Assert.Empty(image.Names);
    }

    [Fact]
    public void AShortOrForeignHeaderIsRefused()
    {
        Assert.Throws<ComponentException>(() => ComponentBinary.Read([]));
        Assert.Throws<ComponentException>(() => ComponentBinary.Read([0x00, 0x61, 0x73]));
        Assert.Throws<ComponentException>(() => ComponentBinary.Read([0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00]));
    }

    [Fact]
    public void ASectionBeyondTheImageOrWithAnUnknownIdIsRefused()
    {
        Assert.Throws<ComponentException>(() => ComponentBinary.Read([0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, 12, 0]));
        Assert.Throws<ComponentException>(() => ComponentBinary.Read([0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, 1, 1]));
    }

    [Fact]
    public void ATruncatedAliasIsRefusedAndAnExactOneIsRead()
    {
        byte[] preamble = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00];
        ComponentImage noLength = ComponentBinary.Read([.. preamble, .. Section(6, [0, 0, 0, 0])]);
        ComponentImage shortName = ComponentBinary.Read([.. preamble, .. Section(6, [0, 0, 0, 0, 2, 0, (byte)'a'])]);
        ComponentImage fits = ComponentBinary.Read([.. preamble, .. Section(6, [0, 0, 0, 0, 3, 0, (byte)'a', (byte)'d', (byte)'d'])]);

        Assert.Throws<ComponentException>(() => noLength.Aliases.ToList());
        Assert.Throws<ComponentException>(() => shortName.Aliases.ToList());
        Assert.Equal([(0u, "add")], fits.Aliases);
    }

    [Fact]
    public void ATruncatedInstanceIsRefusedAndAnExactOneIsRead()
    {
        byte[] preamble = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00];
        ComponentImage shortInstance = ComponentBinary.Read([.. preamble, .. Section(2, [0, 0])]);
        ComponentImage fits = ComponentBinary.Read([.. preamble, .. Section(2, [7, 0, 0, 0])]);

        Assert.Throws<ComponentException>(() => shortInstance.Instances.ToList());
        Assert.Equal([7u], fits.Instances);
    }

    [Fact]
    public void AComponentWithNoRunExportDoesNotLoad()
    {
        var error = Assert.Throws<SyscallException>(() => ComponentModule.Load(ComponentFixture.WithCore(Fixture("component-core"))));

        Assert.Equal(ComponentBinary.Invalid, error.Message);
    }

    [Fact]
    public void LoadRefusesAComponentWithAStartSection()
    {
        byte[] image =
        [
            0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00,
            .. Section(1, Fixture("component-core")),
            .. Section(9, []),
            .. Section(11, Strings("wasi:cli/run@0.2.12")),
        ];

        Assert.Throws<ComponentException>(() => ComponentModule.Load(image));
    }

    [Fact]
    public void LoadRefusesAnImportFromAnotherModuleWithoutAnAlias()
        => Assert.Throws<ComponentException>(() => ComponentModule.Load(ComponentFixture.WithCores([Fixture("component-core"), Fixture("other-module")])));

    [Fact]
    public void ARunExportInTheFirstModuleIsKept()
    {
        ComponentModule module = ComponentModule.Load(ComponentFixture.WithCores([Fixture("component-run-first"), Fixture("component-core")]));

        Assert.NotNull(module);
    }

    [Fact]
    public void AnImportFromAModuleNamedEmptyIsRefused()
        => Assert.Throws<ComponentException>(() => ComponentModule.Load(ComponentFixture.WithCores([Fixture("component-core"), Fixture("component-empty-import")])));

    [Fact]
    public void AnAliasMustMatchTheInstanceAsWellAsTheName()
        => Assert.Throws<ComponentException>(() => ComponentModule.Load(ComponentFixture.WithCores([Fixture("component-core"), Fixture("component-wrong-instance")])));

    [Fact]
    public void AMalformedCoreModuleIsRefusedAsAComponent()
    {
        byte[] image = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, .. Section(1, [0x00]), .. Section(11, Strings("wasi:cli/run@0.2.12"))];

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(ComponentBinary.Read(image)));
    }

    [Fact]
    public void AGatedInterfaceIsRefused()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:cli/environment-async@0.2.0", "wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Theory]
    [InlineData("wasi:cli/environment@0.1.0")]
    [InlineData("wasi:cli/environment@0.1.13")]
    [InlineData("wasi:cli/environment@0.2.11")]
    [InlineData("wasi:cli/environment@0.2.12")]
    [InlineData("wasi:cli/environment@0.2.12.4")]
    [InlineData("wasi:cli/environment@1.0.0")]
    public void AnAcceptableVersionPasses(string name)
    {
        ComponentImage image = ComponentBinary.Read(Component(Strings(name, "wasi:cli/run@0.2.12"), Strings("wasi:cli/run@0.2.12")));

        ComponentProfile.Validate(image);
    }

    [Theory]
    [InlineData("wasi:cli/environment@0.3.0")]
    [InlineData("wasi:cli/environment@0.2.13")]
    [InlineData("wasi:cli/environment@0.x")]
    public void AnUnacceptableVersionIsRefused(string name)
    {
        ComponentImage image = ComponentBinary.Read(Component(Strings(name, "wasi:cli/run@0.2.12"), Strings("wasi:cli/run@0.2.12")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void AnAliasWithNoNameFitsExactly()
    {
        byte[] preamble = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00];
        ComponentImage empty = ComponentBinary.Read([.. preamble, .. Section(6, [0, 0, 0, 0, 0, 0])]);

        Assert.Equal([(0u, string.Empty)], empty.Aliases);
    }

    [Fact]
    public void AComponentWithNoCoreModuleDoesNotLoad()
    {
        byte[] image = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, .. Section(11, Strings("wasi:cli/run@0.2.12"))];

        var error = Assert.Throws<SyscallException>(() => ComponentModule.Load(image));

        Assert.Equal(ComponentBinary.Invalid, error.Message);
    }

    [Fact]
    public void ACoreStartOnlyModuleIsFoundAsTheEntry()
    {
        ComponentModule module = ComponentModule.Load(ComponentFixture.WithCore(Fixture("component-start-only")));

        Assert.NotNull(module);
    }

    private static byte[] Component(byte[] imports, byte[] exports)
        => [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, .. Section(10, imports), .. Section(11, exports)];

    private static byte[] Component(byte[] imports, byte[] exports, byte[] core)
        => [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, .. Section(1, core), .. Section(10, imports), .. Section(11, exports)];

    private static byte[] Fixture(string name)
        => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name + ".wasm"));

    private static byte[] Section(byte id, byte[] payload)
    {
        var section = new MemoryStream();
        section.WriteByte(id);
        WriteLeb(section, (uint)payload.Length);
        section.Write(payload);
        return section.ToArray();
    }

    private static byte[] Strings(params string[] values)
    {
        var data = new MemoryStream();
        foreach (string value in values)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value);
            Span<byte> length = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(length, (ushort)bytes.Length);
            data.Write(length);
            data.Write(bytes);
        }

        return data.ToArray();
    }

    private static void WriteLeb(Stream stream, uint value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }

        stream.WriteByte((byte)value);
    }
}
