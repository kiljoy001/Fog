using System.Numerics;
using Dafny;
using FogSecurity;
using NinePSharp.Fog.Security;
using Xunit;

namespace NinePSharp.Fog.Security.Tests;

// Compiled Dafny does not check requires clauses, so the guard must: each case here is an input
// that the proofs say nothing about, and the guard refuses it before the verified code runs.
public sealed class FogSecurityGuardPreconditionTests
{
    private static readonly _IExportLimits Limits = ExportLimits.create_ExportLimits(16, 4, 4, 8192);

    [Theory]
    [InlineData("a/../..")]
    [InlineData("/etc")]
    [InlineData("etc/")]
    [InlineData("passwd\0.txt")]
    [InlineData("\0")]
    public void ANameHoldingSlashOrNulIsNotWalked(string name)
    {
        string[] root = ["n", "agents"];
        Assert.Equal("relative", Assert.Throws<ArgumentException>(() => FogSecurityGuard.ResolveConfined(root, root, ["x", name])).ParamName);
        var process = Process(root, Cap(true, true, true, true), nomnt: false);
        Assert.Equal("relTarget", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(KernelAt(1), process, root, [name], true, false, false)).ParamName);
        Assert.Equal("mountPointRel", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedMount(KernelAt(1), process, [name])).ParamName);
        Assert.Equal("subRootRel", Assert.Throws<ArgumentException>(() => FogSecurityGuard.RforkProcess(process, 2, [name], Cap(true, true, true, true), false, 1)).ParamName);
    }

    [Fact]
    public void ABaseOutsideTheRootIsRefusedRatherThanReturnedUnconfined()
    {
        // Unchecked, ResolveConfined(["a"], ["b"], [".."]) returns ["b"]: outside the root.
        Assert.Equal("baseDir", Assert.Throws<ArgumentException>(() => FogSecurityGuard.ResolveConfined(["a"], ["b"], [".."])).ParamName);
        Assert.Equal("baseDir", Assert.Throws<ArgumentException>(() => FogSecurityGuard.ResolveConfined(["a", "b"], ["a"], ["c"])).ParamName);
        Assert.Equal("baseDir", Assert.Throws<ArgumentException>(() => FogSecurityGuard.ResolveConfined(["a"], [], ["c"])).ParamName);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("a/b")]
    public void ARootOrBaseThatIsNotCanonicalIsRefused(string bad)
    {
        Assert.Equal("root", Assert.Throws<ArgumentException>(() => FogSecurityGuard.ResolveConfined(["n", bad], ["n", bad], [])).ParamName);
        Assert.Equal("baseDir", Assert.Throws<ArgumentException>(() => FogSecurityGuard.ResolveConfined(["n"], ["n", bad], [])).ParamName);
    }

    [Fact]
    public void NullsAndMalformedUnicodeAreRefused()
    {
        Assert.Throws<ArgumentNullException>(() => FogSecurityGuard.ToDafnyPath(null!));
        Assert.Equal("segments", Assert.Throws<ArgumentException>(() => FogSecurityGuard.ToDafnyPath("a", null!)).ParamName);
        Assert.Equal("segments", Assert.Throws<ArgumentException>(() => FogSecurityGuard.ToDafnyPath("a\uD800")).ParamName);
        Assert.Equal("segments", Assert.Throws<ArgumentException>(() => FogSecurityGuard.ToDafnyPath("\uDC00b")).ParamName);
        Assert.Equal(["\U0001F600"], FogSecurityGuard.FromDafnyPath(FogSecurityGuard.ToDafnyPath("\U0001F600")));
        Assert.Throws<ArgumentNullException>(() => FogSecurityGuard.FromDafnyPath(null!));
        Assert.Throws<ArgumentNullException>(() => FogSecurityGuard.MediatedOpen(null!, Process(["n"], Cap(true, false, false, false), false), ["n"], [], true, false, false));
        Assert.Throws<ArgumentNullException>(() => FogSecurityGuard.MediatedMount(KernelAt(1), null!, []));
        Assert.Throws<ArgumentNullException>(() => FogSecurityGuard.RforkProcess(Process(["n"], Cap(true, false, false, false), false), 2, [], null!, false, 1));
    }

    [Theory]
    [InlineData(-1, 0, 0, 16, 4, 4)]
    [InlineData(0, -1, 0, 16, 4, 4)]
    [InlineData(0, 0, -1, 16, 4, 4)]
    [InlineData(0, 0, 0, -1, 4, 4)]
    [InlineData(0, 0, 0, 16, -1, 4)]
    [InlineData(0, 0, 0, 16, 4, -1)]
    public void ANegativeCountIsRefused(int fids, int pending, int flushes, int sessions, int fidsPerSession, int requests)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FogSecurityGuard.CheckExportAdmission(
            512, fids, pending, flushes, false, sessions, fidsPerSession, requests, 8192, 64, false, false, out _));
    }

    [Theory]
    [InlineData(9000U, 0, 0, 0, 16, 4, 4, 8192U)] // negotiated past the limit
    [InlineData(512U, 5, 0, 0, 16, 4, 4, 8192U)] // fids past the limit
    [InlineData(512U, 0, 6, 1, 16, 4, 4, 8192U)] // requests past the limit
    [InlineData(512U, 0, 2, 2, 16, 4, 4, 8192U)] // two flushes
    [InlineData(512U, 0, 0, 1, 16, 4, 4, 8192U)] // a flush with nothing pending
    [InlineData(255U, 0, 0, 0, 16, 4, 4, 255U)] // a message size too small to use
    [InlineData(512U, 0, 0, 0, 0, 4, 4, 8192U)] // no sessions
    [InlineData(512U, 0, 0, 0, 16, 0, 4, 8192U)] // no fids
    [InlineData(512U, 0, 0, 0, 16, 4, 0, 8192U)] // no requests
    public void ASessionOutsideItsLimitsIsRefused(uint negotiated, int fids, int pending, int flushes, int sessions, int fidsPerSession, int requests, uint maxSize)
    {
        void Check() => FogSecurityGuard.CheckExportAdmission(
            negotiated, fids, pending, flushes, false, sessions, fidsPerSession, requests, maxSize, 64, false, false, out _);
        Assert.Equal("negotiatedSize", Assert.Throws<ArgumentException>(Check).ParamName);
    }

    [Fact]
    public void TheSizesUseTheirWholeUnsignedRange()
    {
        Assert.True(FogSecurityGuard.CheckExportAdmission(uint.MaxValue, 0, 0, 0, false, 1, 1, 1, uint.MaxValue, uint.MaxValue, false, false, out string? reason));
        Assert.Null(reason);
        Assert.False(FogSecurityGuard.CheckExportAdmission(uint.MaxValue - 1, 0, 0, 0, false, 1, 1, 1, uint.MaxValue, uint.MaxValue, false, false, out reason));
        Assert.Equal("invalid-request", reason);
    }

    [Fact]
    public void AProcessThatIsNotValidUnderTheKernelIsRefused()
    {
        string[] root = ["n", "agent"];

        // Ahead of the kernel's generation: a forged or future grant.
        var ahead = Process(root, Cap(true, false, false, false), nomnt: false, policyGen: 2);
        Assert.Equal("process", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(KernelAt(1), ahead, root, [], true, false, false)).ParamName);
        Assert.Equal("process", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedMount(KernelAt(1), ahead, [])).ParamName);
        Assert.Equal("parent", Assert.Throws<ArgumentException>(() => FogSecurityGuard.RforkProcess(ahead, 2, [], Cap(true, false, false, false), false, 1)).ParamName);

        // nomnt with a mount right: the state that would let a sandbox mount.
        var forged = Process(root, Cap(true, false, false, true), nomnt: true);
        Assert.Equal("process", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedMount(KernelAt(1), forged, [])).ParamName);
        Assert.Equal("parent", Assert.Throws<ArgumentException>(() => FogSecurityGuard.RforkProcess(forged, 2, [], Cap(true, false, false, true), false, 1)).ParamName);

        // A root that is not canonical.
        var dotted = Process(["n", ".."], Cap(true, false, false, false), nomnt: false);
        Assert.Equal("process", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(KernelAt(1), dotted, ["n", ".."], [], true, false, false)).ParamName);

        // Negative identities and generations.
        var negativePid = VProcess.create_VProcess(-1, 0, Sequence<Dafny.Rune>.UnicodeFromString("p"), FogSecurityGuard.ToDafnyPath(root), Cap(true, false, false, false), 1, false, true);
        Assert.Equal("process", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(KernelAt(1), negativePid, root, [], true, false, false)).ParamName);
        var negativeParent = VProcess.create_VProcess(1, -1, Sequence<Dafny.Rune>.UnicodeFromString("p"), FogSecurityGuard.ToDafnyPath(root), Cap(true, false, false, false), 1, false, true);
        Assert.Equal("process", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(KernelAt(1), negativeParent, root, [], true, false, false)).ParamName);
        var negativeGen = Process(root, Cap(true, false, false, false), nomnt: false, policyGen: -1);
        Assert.Equal("process", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(KernelAt(1), negativeGen, root, [], true, false, false)).ParamName);
        Assert.Throws<ArgumentOutOfRangeException>(() => FogSecurityGuard.RforkProcess(Process(root, Cap(true, false, false, false), false), -2, [], Cap(true, false, false, false), false, 1));
    }

    [Fact]
    public void ACurrentDirectoryOutsideTheNamespaceIsRefused()
    {
        var process = Process(["n", "agent"], Cap(true, true, true, false), nomnt: true);
        Assert.Equal("currentDir", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(KernelAt(1), process, ["n"], ["agent", "x"], true, false, false)).ParamName);
        Assert.Equal("currentDir", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(KernelAt(1), process, ["n", "other"], ["x"], true, false, false)).ParamName);
        Assert.Equal("currentDir", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(KernelAt(1), process, ["n", "agent", ".."], ["x"], true, false, false)).ParamName);
    }

    [Fact]
    public void AKernelThatIsNotValidIsRefused()
    {
        var process = Process(["n"], Cap(true, false, false, false), nomnt: false);
        var tiny = KernelState.create_KernelState(1, ExportLimits.create_ExportLimits(16, 4, 4, 255));
        Assert.Equal("kernel", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedOpen(tiny, process, ["n"], [], true, false, false)).ParamName);
        var negative = KernelState.create_KernelState(-1, Limits);
        Assert.Equal("kernel", Assert.Throws<ArgumentException>(() => FogSecurityGuard.MediatedMount(negative, process, [])).ParamName);
        Assert.Equal("kernel", Assert.Throws<ArgumentException>(() => FogSecurityGuard.BumpPolicyGeneration(tiny, 5)).ParamName);
    }

    [Fact]
    public void TheGenerationOnlyMovesForward()
    {
        Assert.Equal("nextGen", Assert.Throws<ArgumentException>(() => FogSecurityGuard.BumpPolicyGeneration(KernelAt(3), 3)).ParamName);
        Assert.Equal("nextGen", Assert.Throws<ArgumentException>(() => FogSecurityGuard.BumpPolicyGeneration(KernelAt(3), 2)).ParamName);
        Assert.Equal(new BigInteger(4), FogSecurityGuard.BumpPolicyGeneration(KernelAt(3), 4).dtor_authorityGen);
        Assert.Equal(new BigInteger(ulong.MaxValue), FogSecurityGuard.BumpPolicyGeneration(KernelAt(3), ulong.MaxValue).dtor_authorityGen);
    }

    internal static _ICapability Cap(bool read, bool write, bool exec, bool mount) => Capability.create_Capability(read, write, exec, mount);

    internal static _IKernelState KernelAt(long gen) => KernelState.create_KernelState(gen, Limits);

    internal static _IVProcess Process(string[] root, _ICapability cap, bool nomnt, long policyGen = 1, bool alive = true)
        => VProcess.create_VProcess(1, 0, Sequence<Dafny.Rune>.UnicodeFromString("agent"), FogSecurityGuard.ToDafnyPath(root), cap, policyGen, nomnt, alive);
}
