using System.Buffers.Binary;
using System.Text;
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
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:filesystem/types@0.2.0"),
            Strings("wasi:filesystem/types@0.2.0")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void AnUnknownWasiNamespaceIsRefused()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:unknown/iface@0.2.0", "wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void AGatedImportIsRefusedAtAnAllowedVersion()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:io/streams@0.2.12", "wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Theory]
    [InlineData("wasi:filesystem/types@0.2.12", false)]
    [InlineData("wasi:filesystem/types@0.1.99", false)]
    [InlineData("wasi:filesystem/types@0.2.13", true)]
    [InlineData("wasi:filesystem/types@0.3.0", true)]
    [InlineData("wasi:filesystem/types@0.2", true)]
    [InlineData("wasi:filesystem/types.@0.2.12", false)]
    [InlineData("wasi:filesystem/types.@0.3.0", true)]
    public void VersionsAreCheckedAtTheirBoundaries(string name, bool refused)
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings(name, "wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12")));

        if (refused)
        {
            Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
        }
        else
        {
            ComponentProfile.Validate(image);
        }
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
    public void AMalformedCoreModuleIsAWrappedComponentException()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12"),
            [1, 2, 3]));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void AComponentStartSectionIsRefused()
    {
        ComponentImage image = ComponentBinary.Read([0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, .. Section(9, []), .. Section(11, Strings("wasi:cli/run@0.2.12"))]);

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
    }

    [Fact]
    public void AnAliasMayHaveAnEmptyNameAtTheSectionEnd()
    {
        var image = new ComponentImage([new ComponentSection(6, [0, 0, 0, 0, 0, 0])], []);

        Assert.Equal([(0u, string.Empty)], image.Aliases);
    }

    [Fact]
    public void AnAliasShorterThanItsHeaderIsRefused()
    {
        var image = new ComponentImage([new ComponentSection(6, [0, 0, 0, 0])], []);

        Assert.Throws<ComponentException>(() => image.Aliases);
    }

    [Fact]
    public void AnAliasNameMayEndAtTheSectionEnd()
    {
        var image = new ComponentImage([new ComponentSection(6, [0, 0, 0, 0, 2, 0, (byte)'a', (byte)'b'])], []);

        Assert.Equal([(0u, "ab")], image.Aliases);
    }

    [Fact]
    public void AnAliasNamePastTheSectionIsRefused()
    {
        var image = new ComponentImage([new ComponentSection(6, [0, 0, 0, 0, 10, 0, 0])], []);

        Assert.Throws<ComponentException>(() => image.Aliases);
    }

    [Fact]
    public void AnInstanceNeedsFourBytes()
    {
        var image = new ComponentImage([new ComponentSection(2, [1, 2, 3])], []);

        Assert.Throws<ComponentException>(() => image.Instances);
    }

    [Fact]
    public void ANameIncludesSpacesAndTildesAtThePrintableBounds()
    {
        var image = new ComponentImage(
            [new ComponentSection(10, [0x20, 0x20, 0x20, 0x20, 0x7e, 0x7e, 0x7e, 0x7e])],
            []);

        Assert.Equal(["    ~~~~"], image.Names);
    }

    [Fact]
    public void ANameOfExactlyFourCharactersYieldsInTheMiddleAndAtTheEnd()
    {
        byte[] payload = [(byte)'a', (byte)'b', (byte)'c', (byte)'d', 0, (byte)'e', (byte)'f', (byte)'g', (byte)'h'];
        var image = new ComponentImage([new ComponentSection(10, payload)], []);

        Assert.Equal(["abcd", "efgh"], image.Names);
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
