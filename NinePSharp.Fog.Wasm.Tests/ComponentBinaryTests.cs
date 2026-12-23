using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using NinePSharp.Fog.Kernel;
using NinePSharp.Fog.Wasm;
using NinePSharp.Fog.Wasm.Tests.Support;
using WebAssembly;
using WebAssembly.Runtime;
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
        ComponentImage other = ComponentBinary.Read(Component(Strings("wasi:cli/environment@0.2.0"), Strings("wasi:cli/environment@0.2.0")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(other));
    }

    [Fact]
    public void AnUnknownWasiNamespaceIsRefused()
    {
        ComponentImage image = ComponentBinary.Read(Component(
            Strings("wasi:unknown/iface@0.2.0", "wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12")));
        ComponentImage bogus = ComponentBinary.Read(Component(
            Strings("wasi:bogus/interface@0.2.12", "wasi:cli/run@0.2.12"),
            Strings("wasi:cli/run@0.2.12")));

        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(image));
        Assert.Throws<ComponentException>(() => ComponentProfile.Validate(bogus));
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
    public void APreview1CoreImportNeedsNoComponentAlias()
    {
        Assert.Throws<ComponentException>(() => ComponentModule.Load(ComponentFixture.WithCore(CoreImporting("wasi_snapshot_preview1", "proc_exit"))));
    }

    [Fact]
    public void ACrossModuleImportWithAMatchingAliasLinks()
    {
        ComponentModule module = ComponentModule.Load(ComponentFixture.WithCores([Fixture("component-link-a"), Fixture("component-link-b")]));

        Assert.NotNull(module);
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

    [Fact]
    public void LoadRefusesAProfileWithoutRun()
    {
        byte[] image = ComponentFixture.WithCore(CoreExporting("run"), run: "wasi:filesystem/types@0.2.0");

        Assert.Throws<ComponentException>(() => ComponentModule.Load(image));
    }

    [Fact]
    public void AnImportFromAnEmptyModuleNeedsAnAlias()
    {
        byte[] image = ComponentFixture.WithCores([CoreExporting("run"), CoreImporting(string.Empty, "x")]);

        Assert.Throws<ComponentException>(() => ComponentModule.Load(image));
    }

    [Fact]
    public void AnAliasWithTheWrongNameDoesNotLink()
    {
        byte[] image = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00,
            .. Section(1, Fixture("component-link-a")), .. Section(1, Fixture("component-link-b")),
            .. Section(2, [0, 0, 0, 0]), .. Section(6, [0, 0, 0, 0, 3, 0, (byte)'b', (byte)'a', (byte)'d']),
            .. Section(11, Strings("wasi:cli/run@0.2.12"))];

        Assert.Throws<ComponentException>(() => ComponentModule.Load(image));
    }

    [Fact]
    public void AnUnderscoreStartIsTheFallbackEntry()
    {
        ComponentModule module = ComponentModule.Load(ComponentFixture.WithCore(CoreExporting("_start")));

        Assert.NotNull(module);
    }

    [Fact]
    public async Task LoadKeepsTheFirstRunAndRunAsyncDisposesEveryInstance()
    {
        ComponentModule module = ComponentModule.Load(ComponentFixture.WithCores([CoreExporting("run"), CoreExporting("go")]));
        FieldInfo field = typeof(ComponentModule).GetField("instances", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var instances = (IReadOnlyList<Instance<object>>)field.GetValue(module)!;
        Assert.Equal(2, instances.Count);
        Process process = await FogKernel.InMemory(new Dictionary<string, ProgramMain>()).BootAsync();

        await Assert.ThrowsAsync<ExitException>(() => module.RunAsync(process, []));

        Assert.Throws<ObjectDisposedException>(() =>
        {
            object exports = instances[0].Exports;
            Assert.NotNull(exports);
        });
    }

    [Fact]
    public void AComponentWithJustThePreambleIsValid()
    {
        ComponentImage image = ComponentBinary.Read([0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00]);

        Assert.Empty(image.Sections);
        Assert.Empty(image.CoreModules);
    }

    [Fact]
    public void AComponentHeaderMustMatch()
    {
        byte[] image = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

        Assert.Throws<ComponentException>(() => ComponentBinary.Read(image));
    }

    [Fact]
    public void ASectionIdPastElevenIsRefused()
    {
        byte[] image = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, 12, 0];

        Assert.Throws<ComponentException>(() => ComponentBinary.Read(image));
    }

    [Fact]
    public void ASectionPayloadPastTheImageIsRefused()
    {
        byte[] image = [0x00, 0x61, 0x73, 0x6d, 0x0d, 0x00, 0x01, 0x00, 1, 10, 0, 0];

        Assert.Throws<ComponentException>(() => ComponentBinary.Read(image));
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

    private static byte[] CoreExporting(string name)
    {
        byte[] export = [1, (byte)name.Length, .. Encoding.ASCII.GetBytes(name), 0, 0];
        return [0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00,
            0x01, 0x04, 0x01, 0x60, 0x00, 0x00,
            0x03, 0x02, 0x01, 0x00,
            0x05, 0x03, 0x01, 0x00, 0x01,
            .. Section(7, export),
            0x0a, 0x04, 0x01, 0x02, 0x00, 0x0b];
    }

    private static byte[] CoreImporting(string module, string field)
    {
        byte[] import = [1, (byte)module.Length, .. Encoding.ASCII.GetBytes(module), (byte)field.Length, .. Encoding.ASCII.GetBytes(field), 0, 0];
        return [0x00, 0x61, 0x73, 0x6d, 0x01, 0x00, 0x00, 0x00,
            0x01, 0x04, 0x01, 0x60, 0x00, 0x00,
            0x02, (byte)import.Length, .. import,
            0x05, 0x03, 0x01, 0x00, 0x01];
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
