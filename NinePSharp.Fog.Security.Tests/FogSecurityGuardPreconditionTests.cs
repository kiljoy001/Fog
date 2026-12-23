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
    // What the guard says of each refusal.
    private const string Walked = "a walked name holds '/' or NUL";
    private const string RootNotCanonical = "the root is not canonical";
    private const string BaseNotCanonical = "the base is not canonical";
    private const string BaseOutside = "the base is not inside the root";
    private const string NullSegment = "a path segment is null";
    private const string BadUnicode = "a path segment is not well-formed Unicode";
    private const string SessionOutside = "the session is outside its limits";
    private const string ProcessNotValid = "the process is not valid under the current policy generation";
    private const string DirNotCanonical = "the current directory is not canonical";
    private const string DirOutside = "the current directory is outside the namespace";
    private const string KernelNotValid = "the kernel state is not valid";
    private const string NoAdvance = "the generation does not advance";
    private const string NegativeCount = "a count is negative";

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
        Refused(() => FogSecurityGuard.ResolveConfined(root, root, ["x", name]), "relative", Walked);
        var process = Process(root, Cap(true, true, true, true), nomnt: false);
        Refused(() => FogSecurityGuard.MediatedOpen(KernelAt(1), process, root, [name], true, false, false), "relTarget", Walked);
        Refused(() => FogSecurityGuard.MediatedMount(KernelAt(1), process, [name]), "mountPointRel", Walked);
        Refused(() => FogSecurityGuard.RforkProcess(process, 2, [name], Cap(true, true, true, true), false, 1), "subRootRel", Walked);
    }

    [Fact]
    public void ABaseOutsideTheRootIsRefusedRatherThanReturnedUnconfined()
    {
        // Unchecked, ResolveConfined(["a"], ["b"], [".."]) returns ["b"]: outside the root.
        Refused(() => FogSecurityGuard.ResolveConfined(["a"], ["b"], [".."]), "baseDir", BaseOutside);
        Refused(() => FogSecurityGuard.ResolveConfined(["a", "b"], ["a"], ["c"]), "baseDir", BaseOutside);
        Refused(() => FogSecurityGuard.ResolveConfined(["a"], [], ["c"]), "baseDir", BaseOutside);
    }

    [Theory]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    [InlineData("a/b")]
    public void ARootOrBaseThatIsNotCanonicalIsRefused(string bad)
    {
        Refused(() => FogSecurityGuard.ResolveConfined(["n", bad], ["n", bad], []), "root", RootNotCanonical);
        Refused(() => FogSecurityGuard.ResolveConfined(["n"], ["n", bad], []), "baseDir", BaseNotCanonical);
    }

    [Fact]
    public void NullsAndMalformedUnicodeAreRefused()
    {
        Assert.Throws<ArgumentNullException>(() => FogSecurityGuard.ToDafnyPath(null!));
        Refused(() => FogSecurityGuard.ToDafnyPath("a", null!), "segments", NullSegment);
        Refused(() => FogSecurityGuard.ToDafnyPath("a\uD800"), "segments", BadUnicode);
        Refused(() => FogSecurityGuard.ToDafnyPath("\uDC00b"), "segments", BadUnicode);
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
        void Check() => FogSecurityGuard.CheckExportAdmission(
            512, fids, pending, flushes, false, sessions, fidsPerSession, requests, 8192, 64, false, false, out _);
        Assert.StartsWith(NegativeCount, Assert.Throws<ArgumentOutOfRangeException>(Check).Message, StringComparison.Ordinal);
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
        Refused(Check, "negotiatedSize", SessionOutside);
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
        Refused(() => FogSecurityGuard.MediatedOpen(KernelAt(1), ahead, root, [], true, false, false), "process", ProcessNotValid);
        Refused(() => FogSecurityGuard.MediatedMount(KernelAt(1), ahead, []), "process", ProcessNotValid);
        Refused(() => FogSecurityGuard.RforkProcess(ahead, 2, [], Cap(true, false, false, false), false, 1), "parent", ProcessNotValid);

        // nomnt with a mount right: the state that would let a sandbox mount.
        var forged = Process(root, Cap(true, false, false, true), nomnt: true);
        Refused(() => FogSecurityGuard.MediatedMount(KernelAt(1), forged, []), "process", ProcessNotValid);
        Refused(() => FogSecurityGuard.RforkProcess(forged, 2, [], Cap(true, false, false, true), false, 1), "parent", ProcessNotValid);

        // A root that is not canonical.
        var dotted = Process(["n", ".."], Cap(true, false, false, false), nomnt: false);
        Refused(() => FogSecurityGuard.MediatedOpen(KernelAt(1), dotted, ["n", ".."], [], true, false, false), "process", ProcessNotValid);

        // Negative identities and generations.
        var negativePid = VProcess.create_VProcess(-1, 0, Sequence<Dafny.Rune>.UnicodeFromString("p"), FogSecurityGuard.ToDafnyPath(root), Cap(true, false, false, false), 1, false, true);
        Refused(() => FogSecurityGuard.MediatedOpen(KernelAt(1), negativePid, root, [], true, false, false), "process", ProcessNotValid);
        var negativeParent = VProcess.create_VProcess(1, -1, Sequence<Dafny.Rune>.UnicodeFromString("p"), FogSecurityGuard.ToDafnyPath(root), Cap(true, false, false, false), 1, false, true);
        Refused(() => FogSecurityGuard.MediatedOpen(KernelAt(1), negativeParent, root, [], true, false, false), "process", ProcessNotValid);
        var negativeGen = Process(root, Cap(true, false, false, false), nomnt: false, policyGen: -1);
        Refused(() => FogSecurityGuard.MediatedOpen(KernelAt(1), negativeGen, root, [], true, false, false), "process", ProcessNotValid);
        Assert.StartsWith(NegativeCount, Assert.Throws<ArgumentOutOfRangeException>(() => FogSecurityGuard.RforkProcess(Process(root, Cap(true, false, false, false), false), -2, [], Cap(true, false, false, false), false, 1)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACurrentDirectoryOutsideTheNamespaceIsRefused()
    {
        var process = Process(["n", "agent"], Cap(true, true, true, false), nomnt: true);
        Refused(() => FogSecurityGuard.MediatedOpen(KernelAt(1), process, ["n"], ["agent", "x"], true, false, false), "currentDir", DirOutside);
        Refused(() => FogSecurityGuard.MediatedOpen(KernelAt(1), process, ["n", "other"], ["x"], true, false, false), "currentDir", DirOutside);
        Refused(() => FogSecurityGuard.MediatedOpen(KernelAt(1), process, ["n", "agent", ".."], ["x"], true, false, false), "currentDir", DirNotCanonical);
    }

    [Fact]
    public void AKernelThatIsNotValidIsRefused()
    {
        var process = Process(["n"], Cap(true, false, false, false), nomnt: false);
        var tiny = KernelState.create_KernelState(1, ExportLimits.create_ExportLimits(16, 4, 4, 255));
        Refused(() => FogSecurityGuard.MediatedOpen(tiny, process, ["n"], [], true, false, false), "kernel", KernelNotValid);
        var negative = KernelState.create_KernelState(-1, Limits);
        Refused(() => FogSecurityGuard.MediatedMount(negative, process, []), "kernel", KernelNotValid);
        Refused(() => FogSecurityGuard.BumpPolicyGeneration(tiny, 5), "kernel", KernelNotValid);
    }

    [Fact]
    public void TheGenerationOnlyMovesForward()
    {
        Refused(() => FogSecurityGuard.BumpPolicyGeneration(KernelAt(3), 3), "nextGen", NoAdvance);
        Refused(() => FogSecurityGuard.BumpPolicyGeneration(KernelAt(3), 2), "nextGen", NoAdvance);
        Assert.Equal(new BigInteger(4), FogSecurityGuard.BumpPolicyGeneration(KernelAt(3), 4).dtor_authorityGen);
        Assert.Equal(new BigInteger(ulong.MaxValue), FogSecurityGuard.BumpPolicyGeneration(KernelAt(3), ulong.MaxValue).dtor_authorityGen);
    }

    // A process whose pid is 0 is a process: ValidProcess asks nothing of the pid but that it is a nat.
    [Fact]
    public void AProcessNumberedZeroIsValid()
    {
        var zero = VProcess.create_VProcess(0, 0, Sequence<Dafny.Rune>.UnicodeFromString("p"), FogSecurityGuard.ToDafnyPath("n"), Cap(true, false, false, false), 1, false, true);
        Assert.True(FogSecurityGuard.MediatedOpen(KernelAt(1), zero, ["n"], [], true, false, false).Allowed);
    }

    internal static _ICapability Cap(bool read, bool write, bool exec, bool mount) => Capability.create_Capability(read, write, exec, mount);

    internal static _IKernelState KernelAt(long gen) => KernelState.create_KernelState(gen, Limits);

    internal static _IVProcess Process(string[] root, _ICapability cap, bool nomnt, long policyGen = 1, bool alive = true)
        => VProcess.create_VProcess(1, 0, Sequence<Dafny.Rune>.UnicodeFromString("agent"), FogSecurityGuard.ToDafnyPath(root), cap, policyGen, nomnt, alive);

    // The refusal's parameter and its reason, which ArgumentException's message begins with.
    private static void Refused(Action call, string parameter, string why)
    {
        var refused = Assert.Throws<ArgumentException>(call);
        Assert.Equal(parameter, refused.ParamName);
        Assert.StartsWith(why, refused.Message, StringComparison.Ordinal);
    }
}
