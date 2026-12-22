using System.Numerics;
using Dafny;
using FogSecurity;
using NinePSharp.Fog.Security;
using Xunit;

namespace NinePSharp.Fog.Security.Tests;

public sealed class FogSecurityTests
{
    [Fact]
    public void ResolveConfined_ClampsParentTraversalAtNamespaceRoot()
    {
        string[] root = ["n", "agents", "agent-1"];
        string[] baseDir = ["n", "agents", "agent-1", "work"];
        string[] rel = ["..", "..", "..", "etc", "passwd"];

        string[] resolved = FogSecurityGuard.ResolveConfined(root, baseDir, rel);

        Assert.Equal(["n", "agents", "agent-1", "etc", "passwd"], resolved);
    }

    [Fact]
    public void ExportAdmission_ReservesOneFlushSlotEvenWhenRequestsSaturated()
    {
        // requestsPerSession = 4, pending = 4, flushes = 0 => non-flush rejected, flush allowed
        bool nonFlushOk = FogSecurityGuard.CheckExportAdmission(
            negotiatedSize: 8192,
            fids: 2,
            pending: 4,
            flushes: 0,
            expired: false,
            maxSessions: 16,
            fidsPerSession: 64,
            requestsPerSession: 4,
            maxMessageSize: 8192,
            msgSize: 128,
            isFlush: false,
            allocatesNewFid: false,
            out string? nonFlushReason);

        Assert.False(nonFlushOk);
        Assert.Equal("busy", nonFlushReason);

        bool flushOk = FogSecurityGuard.CheckExportAdmission(
            negotiatedSize: 8192,
            fids: 2,
            pending: 4,
            flushes: 0,
            expired: false,
            maxSessions: 16,
            fidsPerSession: 64,
            requestsPerSession: 4,
            maxMessageSize: 8192,
            msgSize: 128,
            isFlush: true,
            allocatesNewFid: false,
            out string? flushReason);

        Assert.True(flushOk);
        Assert.Null(flushReason);
    }

    [Fact]
    public void RforkProcess_AttenuatesCapabilitiesAndKeepsNomntSticky()
    {
        var parentCap = Capability.create_Capability(true, true, true, true);
        var parent = VProcess.create_VProcess(
            new BigInteger(1),
            new BigInteger(0),
            Sequence<Dafny.Rune>.UnicodeFromString("agent-host"),
            FogSecurityGuard.ToDafnyPath("n", "agents"),
            parentCap,
            new BigInteger(1),
            false,
            true);

        // Child requests full capabilities, but adds nomnt=true and subRoot="sandbox-42"
        var child = FogSecurityGuard.RforkProcess(
            parent,
            childPid: 2,
            subRootRel: ["sandbox-42"],
            requestedCap: Capability.create_Capability(true, true, true, true),
            addNomnt: true,
            authorityGen: 1);

        Assert.True(child.dtor_nomnt);
        Assert.False(child.dtor_cap.dtor_canMount);
        Assert.Equal(["n", "agents", "sandbox-42"], FogSecurityGuard.FromDafnyPath(child.dtor_nsRoot));

        // Even if grandchild asks for nomnt=false, nomnt remains sticky
        var grandchild = FogSecurityGuard.RforkProcess(
            child,
            childPid: 3,
            subRootRel: ["..", "..", "escape"],
            requestedCap: Capability.create_Capability(true, false, false, true),
            addNomnt: false,
            authorityGen: 1);

        Assert.True(grandchild.dtor_nomnt);
        Assert.False(grandchild.dtor_cap.dtor_canMount);
        Assert.False(grandchild.dtor_cap.dtor_canWrite);
        Assert.Equal(["n", "agents", "sandbox-42", "escape"], FogSecurityGuard.FromDafnyPath(grandchild.dtor_nsRoot));
    }

    [Fact]
    public void KernelMediation_RevokesStalePolicyGenerationAndBlocksNomntMount()
    {
        var limits = ExportLimits.create_ExportLimits(
            new BigInteger(16),
            new BigInteger(64),
            new BigInteger(8),
            new BigInteger(8192));
        var kernelGen1 = KernelState.create_KernelState(new BigInteger(1), limits);

        var proc = VProcess.create_VProcess(
            new BigInteger(10),
            new BigInteger(1),
            Sequence<Dafny.Rune>.UnicodeFromString("mcp-agent"),
            FogSecurityGuard.ToDafnyPath("n", "scratch"),
            Capability.create_Capability(true, true, false, false),
            new BigInteger(1),
            true,
            true);

        var (openOk, _, resolved) = FogSecurityGuard.MediatedOpen(
            kernelGen1,
            proc,
            ["n", "scratch"],
            ["..", "secret"],
            needRead: true,
            needWrite: false,
            needExec: false);

        Assert.True(openOk);
        Assert.Equal(["n", "scratch", "secret"], resolved);

        var (mountOk, mountReason, _) = FogSecurityGuard.MediatedMount(kernelGen1, proc, ["mnt"]);
        Assert.False(mountOk);
        Assert.Equal("nomnt-denied", mountReason);

        // Bump policy generation => stale process view is immediately revoked
        var kernelGen2 = __default.BumpPolicyGeneration(kernelGen1, new BigInteger(2));
        var (afterBumpOk, afterBumpReason, _) = FogSecurityGuard.MediatedOpen(
            kernelGen2,
            proc,
            ["n", "scratch"],
            ["file.txt"],
            needRead: true,
            needWrite: false,
            needExec: false);

        Assert.False(afterBumpOk);
        Assert.Equal("policy-revoked", afterBumpReason);
    }
}
