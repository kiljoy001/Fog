using System.Numerics;
using Dafny;
using FogSecurity;
using FsCheck.Xunit;
using NinePSharp.Fog.Security;
using Xunit;
using static NinePSharp.Fog.Security.Tests.FogSecurityGuardPreconditionTests;

namespace NinePSharp.Fog.Security.Tests;

// The proofs say what the verified functions do for every input; these check that the compiled
// C# and the guard around it agree, on random inputs, with an independent model written here.
public sealed class FogSecurityPropertyTests
{
    private static readonly string[] Names = ["a", "b", "etc", "passwd", "\u00e9t\u00e9", "\U0001F600"];
    private static readonly string[] Walk = ["..", ".", string.Empty, "..", "a", "b", "etc", "passwd"];

    [Property(MaxTest = 500)]
    public void AWalkNeverLeavesTheRootAndMatchesAClampedStack(byte[] rootPicks, byte[] basePicks, byte[] relPicks)
    {
        string[] root = Pick(rootPicks, Names, 4);
        string[] baseDir = [.. root, .. Pick(basePicks, Names, 4)];
        string[] rel = Pick(relPicks, Walk, 24);

        string[] resolved = FogSecurityGuard.ResolveConfined(root, baseDir, rel);

        var model = new List<string>(baseDir);
        foreach (string name in rel)
        {
            if (name == "..")
            {
                if (model.Count > root.Length)
                {
                    model.RemoveAt(model.Count - 1);
                }
            }
            else if (name is not ("" or "."))
            {
                model.Add(name);
            }
        }

        Assert.Equal(model, resolved);
        Assert.Equal(root, resolved.Take(root.Length));
        Assert.All(resolved, name => Assert.True(name.Length > 0 && name is not ("." or "..") && !name.Contains('/') && !name.Contains('\0')));
    }

    [Property(MaxTest = 500)]
    public void EnoughParentsFromAnywhereReachTheRootAndNoFurther(byte[] rootPicks, byte[] basePicks, byte extra)
    {
        string[] root = Pick(rootPicks, Names, 4);
        string[] baseDir = [.. root, .. Pick(basePicks, Names, 6)];
        string[] rel = Enumerable.Repeat("..", baseDir.Length - root.Length + (extra % 8)).ToArray();
        Assert.Equal(root, FogSecurityGuard.ResolveConfined(root, baseDir, rel));
    }

    [Property(MaxTest = 500)]
    public void AFrameLargerThanTheNegotiatedSizeIsNeverAdmitted(uint negotiated, uint over, bool flush, bool allocates)
    {
        uint max = uint.MaxValue;
        negotiated = Math.Max(1, negotiated % (max - 1));
        uint size = negotiated + 1 + (over % (max - negotiated));
        Assert.False(FogSecurityGuard.CheckExportAdmission(negotiated, 0, 0, 0, false, 1, 1, 1, max, size, flush, allocates, out string? reason));
        Assert.Equal("invalid-request", reason);
        Assert.True(FogSecurityGuard.CheckExportAdmission(negotiated, 0, 0, 0, false, 1, 1, 1, max, negotiated, flush, false, out _));
    }

    // Drive a session through a random run of requests and completions. The guard decides each
    // admission; the counts it is given must never leave the bounds the model holds them to.
    [Property(MaxTest = 300)]
    public void ARandomRunOfRequestsStaysInsideTheSessionLimits(byte[] ops, byte fidLimit, byte requestLimit)
    {
        int fidsPerSession = 1 + (fidLimit % 4);
        int requestsPerSession = 1 + (requestLimit % 4);
        int fids = 0;
        var inFlight = new List<(bool Flush, bool Fid)>();
        foreach (byte op in ops)
        {
            if ((op & 1) == 0 && inFlight.Count > 0)
            {
                // A reply: a fid the request allocated stays held until a clunk.
                var done = inFlight[op % inFlight.Count];
                inFlight.Remove(done);
                continue;
            }

            if ((op & 6) == 6 && fids > 0)
            {
                fids--; // a clunk that already finished
                continue;
            }

            bool isFlush = (op & 8) != 0;
            bool allocates = (op & 16) != 0;
            int pending = inFlight.Count;
            int flushes = inFlight.Count(r => r.Flush);
            int heldFids = fids + inFlight.Count(r => r.Fid);
            bool admitted = FogSecurityGuard.CheckExportAdmission(
                512, heldFids, pending, flushes, false, 1, fidsPerSession, requestsPerSession, 512, 64, isFlush, allocates, out string? reason);

            bool expected = isFlush ? flushes == 0 : pending - flushes < requestsPerSession;
            expected &= !allocates || heldFids < fidsPerSession;
            Assert.Equal(expected, admitted);
            Assert.Equal(admitted, reason is null);
            if (admitted)
            {
                inFlight.Add((isFlush, allocates));
                if (allocates)
                {
                    fids++;
                    inFlight[^1] = (isFlush, false); // counted in fids from admission, as AdmitRequest does
                }
            }

            Assert.True(fids <= fidsPerSession);
            Assert.True(inFlight.Count(r => r.Flush) <= 1);
            Assert.True(inFlight.Count(r => !r.Flush) <= requestsPerSession);
        }
    }

    [Property(MaxTest = 300)]
    public void AChainOfForksNeverGainsRightsRootOrMounts(byte[] steps, byte parentBits, bool parentNomnt)
    {
        var parentCap = Bits(parentBits);
        if (parentNomnt)
        {
            parentCap = Cap(parentCap.dtor_canRead, parentCap.dtor_canWrite, parentCap.dtor_canExec, false);
        }

        _IVProcess origin = Process(["n", "agents"], parentCap, parentNomnt);
        _IVProcess current = origin;
        bool sawNomnt = parentNomnt;
        long pid = 2;
        foreach (byte step in steps.Take(12))
        {
            string[] rel = Pick([step, (byte)(step >> 3), (byte)(step >> 5)], Walk, 3);
            bool addNomnt = (step & 0x80) != 0;
            _IVProcess child = FogSecurityGuard.RforkProcess(current, pid++, rel, Bits(step), addNomnt, 1);

            Assert.True(__default.CapSubset(child.dtor_cap, current.dtor_cap));
            Assert.True(__default.CapSubset(child.dtor_cap, origin.dtor_cap));
            Assert.True(__default.HasPrefix(child.dtor_nsRoot, current.dtor_nsRoot));
            Assert.True(__default.HasPrefix(child.dtor_nsRoot, origin.dtor_nsRoot));
            sawNomnt |= addNomnt;
            Assert.Equal(sawNomnt, child.dtor_nomnt);
            if (sawNomnt)
            {
                Assert.False(child.dtor_cap.dtor_canMount);
                Assert.Equal("nomnt-denied", FogSecurityGuard.MediatedMount(KernelAt(1), child, ["mnt"]).Reason);
            }

            Assert.Equal(current.dtor_pid, child.dtor_parentPid);
            Assert.Equal(origin.dtor_principal, child.dtor_principal);
            current = child;
        }
    }

    [Property(MaxTest = 500)]
    public void AnOpenIsAllowedOnlyWithTheRightsItNeedsAndInsideTheNamespace(byte capBits, byte needBits, byte[] relPicks, bool alive, byte gens)
    {
        long processGen = gens % 3;
        long kernelGen = processGen + ((gens >> 2) % 2);
        var cap = Bits(capBits);
        var process = Process(["n", "agent"], Cap(cap.dtor_canRead, cap.dtor_canWrite, cap.dtor_canExec, false), nomnt: true, policyGen: processGen, alive: alive);
        bool needRead = (needBits & 1) != 0, needWrite = (needBits & 2) != 0, needExec = (needBits & 4) != 0;

        var (allowed, reason, resolved) = FogSecurityGuard.MediatedOpen(
            KernelAt(kernelGen), process, ["n", "agent"], Pick(relPicks, Walk, 10), needRead, needWrite, needExec);

        bool rights = (!needRead || cap.dtor_canRead) && (!needWrite || cap.dtor_canWrite) && (!needExec || cap.dtor_canExec);
        Assert.Equal(alive && processGen == kernelGen && rights, allowed);
        Assert.Equal(allowed, reason is null);
        if (!alive)
        {
            Assert.Equal("process-dead", reason);
        }
        else if (processGen != kernelGen)
        {
            Assert.Equal("policy-revoked", reason);
        }

        Assert.Equal(["n", "agent"], resolved.Take(2));
    }

    [Property(MaxTest = 500)]
    public void AMountIsAllowedOnlyToALiveCurrentMounterAndStaysInsideTheNamespace(byte capBits, bool nomnt, byte[] relPicks, bool alive, byte gens)
    {
        long processGen = gens % 3;
        long kernelGen = processGen + ((gens >> 2) % 2);
        var cap = Bits(capBits);
        if (nomnt)
        {
            cap = Cap(cap.dtor_canRead, cap.dtor_canWrite, cap.dtor_canExec, false);
        }

        var process = Process(["n", "agent"], cap, nomnt, policyGen: processGen, alive: alive);
        string[] rel = Pick(relPicks, Walk, 10);

        var (allowed, reason, target) = FogSecurityGuard.MediatedMount(KernelAt(kernelGen), process, rel);

        Assert.Equal(alive && processGen == kernelGen && !nomnt && cap.dtor_canMount, allowed);
        Assert.Equal(allowed, reason is null);
        Assert.Equal(FogSecurityGuard.ResolveConfined(["n", "agent"], ["n", "agent"], rel), target);
        Assert.Equal(["n", "agent"], target.Take(2));
    }

    [Property(MaxTest = 200)]
    public void EveryBumpRevokesEveryProcessFromBeforeIt(byte bumps, byte capBits)
    {
        _IKernelState kernel = KernelAt(1);
        var process = Process(["n"], Bits(capBits), nomnt: false);
        ulong gen = 1;
        for (int i = 0; i <= bumps % 5; i++)
        {
            gen += 1 + (ulong)(capBits % 3);
            kernel = FogSecurityGuard.BumpPolicyGeneration(kernel, gen);
            Assert.Equal("policy-revoked", FogSecurityGuard.MediatedOpen(kernel, process, ["n"], ["x"], false, false, false).Reason);
            Assert.Equal("policy-revoked", FogSecurityGuard.MediatedMount(kernel, process, ["x"]).Reason);
        }
    }

    private static string[] Pick(byte[]? picks, string[] from, int max)
        => (picks ?? []).Take(max).Select(b => from[b % from.Length]).ToArray();

    private static _ICapability Bits(byte b) => Cap((b & 1) != 0, (b & 2) != 0, (b & 4) != 0, (b & 8) != 0);
}
