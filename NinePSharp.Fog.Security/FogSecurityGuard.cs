using System.Numerics;
using Dafny;
using FogSecurity;

namespace NinePSharp.Fog.Security;

/// <summary>
/// C# facade over the Dafny-verified <c>FogSecurity</c> TCB for vNamespaces, vProcesses, and vKernel.
/// </summary>
/// <remarks>
/// Compiled Dafny does not check a function's <c>requires</c> clauses: its proofs hold only for
/// arguments that meet them. Every entry point here checks the preconditions of the function it
/// calls, with the compiled predicates themselves, and throws rather than call outside them.
/// </remarks>
public static class FogSecurityGuard
{
    public static ISequence<ISequence<Dafny.Rune>> ToDafnyPath(params string[] segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ISequence<Dafny.Rune>[] items = new ISequence<Dafny.Rune>[segments.Length];
        for (int i = 0; i < segments.Length; i++)
        {
            string segment = segments[i] ?? throw new ArgumentException("a path segment is null", nameof(segments));
            if (HasLoneSurrogate(segment))
            {
                throw new ArgumentException("a path segment is not well-formed Unicode", nameof(segments));
            }

            items[i] = Sequence<Dafny.Rune>.UnicodeFromString(segment);
        }

        return Sequence<ISequence<Dafny.Rune>>.FromArray(items);
    }

    public static string[] FromDafnyPath(ISequence<ISequence<Dafny.Rune>> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string[] result = new string[path.Count];
        for (int i = 0; i < path.Count; i++)
        {
            result[i] = path.Select(i).ToVerbatimString(false);
        }

        return result;
    }

    public static string[] ResolveConfined(string[] root, string[] baseDir, string[] relative)
    {
        var dRoot = ToDafnyPath(root);
        var dBase = ToDafnyPath(baseDir);
        var dRel = ToDafnyPath(relative);
        Require(__default.IsCanonicalPath(dRoot), nameof(root), "the root is not canonical");
        Require(__default.IsCanonicalPath(dBase), nameof(baseDir), "the base is not canonical");
        Require(__default.HasPrefix(dBase, dRoot), nameof(baseDir), "the base is not inside the root");
        Require(__default.IsWalkablePath(dRel), nameof(relative), "a walked name holds '/' or NUL");
        return FromDafnyPath(__default.ResolveConfined(dRoot, dBase, dRel));
    }

    public static bool CheckExportAdmission(
        uint negotiatedSize,
        int fids,
        int pending,
        int flushes,
        bool expired,
        int maxSessions,
        int fidsPerSession,
        int requestsPerSession,
        uint maxMessageSize,
        uint msgSize,
        bool isFlush,
        bool allocatesNewFid,
        out string? rejectionReason)
    {
        RequireNat(fids, nameof(fids));
        RequireNat(pending, nameof(pending));
        RequireNat(flushes, nameof(flushes));
        RequireNat(maxSessions, nameof(maxSessions));
        RequireNat(fidsPerSession, nameof(fidsPerSession));
        RequireNat(requestsPerSession, nameof(requestsPerSession));

        var session = SessionState.create_SessionState(
            new BigInteger(negotiatedSize),
            new BigInteger(fids),
            new BigInteger(pending),
            new BigInteger(flushes),
            expired);
        var limits = ExportLimits.create_ExportLimits(
            new BigInteger(maxSessions),
            new BigInteger(fidsPerSession),
            new BigInteger(requestsPerSession),
            new BigInteger(maxMessageSize));
        Require(__default.ValidSession(session, limits), nameof(negotiatedSize), "the session is outside its limits");

        _IDispatchVerdict verdict = __default.CheckExportAdmission(
            session,
            limits,
            new BigInteger(msgSize),
            isFlush,
            allocatesNewFid);

        if (verdict.is_Allow)
        {
            rejectionReason = null;
            return true;
        }

        rejectionReason = verdict.dtor_reason.ToVerbatimString(false);
        return false;
    }

    public static _IVProcess RforkProcess(
        _IVProcess parent,
        long childPid,
        string[] subRootRel,
        _ICapability requestedCap,
        bool addNomnt,
        ulong authorityGen)
    {
        ArgumentNullException.ThrowIfNull(requestedCap);
        RequireNat(childPid, nameof(childPid));
        var gen = new BigInteger(authorityGen);
        RequireProcess(parent, gen, nameof(parent));
        var rel = ToDafnyPath(subRootRel);
        Require(__default.IsWalkablePath(rel), nameof(subRootRel), "a walked name holds '/' or NUL");
        return __default.RforkProcess(parent, new BigInteger(childPid), rel, requestedCap, addNomnt, gen);
    }

    public static _IKernelState BumpPolicyGeneration(_IKernelState kernel, ulong nextGen)
    {
        RequireKernel(kernel, nameof(kernel));
        var next = new BigInteger(nextGen);
        Require(next > kernel.dtor_authorityGen, nameof(nextGen), "the generation does not advance");
        return __default.BumpPolicyGeneration(kernel, next);
    }

    public static (bool Allowed, string? Reason, string[] ResolvedPath) MediatedOpen(
        _IKernelState kernel,
        _IVProcess process,
        string[] currentDir,
        string[] relTarget,
        bool needRead,
        bool needWrite,
        bool needExec)
    {
        RequireKernel(kernel, nameof(kernel));
        RequireProcess(process, kernel.dtor_authorityGen, nameof(process));
        var dir = ToDafnyPath(currentDir);
        var rel = ToDafnyPath(relTarget);
        Require(__default.IsCanonicalPath(dir), nameof(currentDir), "the current directory is not canonical");
        Require(__default.HasPrefix(dir, process.dtor_nsRoot), nameof(currentDir), "the current directory is outside the namespace");
        Require(__default.IsWalkablePath(rel), nameof(relTarget), "a walked name holds '/' or NUL");

        var result = __default.MediatedOpen(kernel, process, dir, rel, needRead, needWrite, needExec);
        _IDispatchVerdict verdict = result.dtor__0;
        string[] resolved = FromDafnyPath(result.dtor__1);
        return verdict.is_Allow
            ? (true, null, resolved)
            : (false, verdict.dtor_reason.ToVerbatimString(false), resolved);
    }

    public static (bool Allowed, string? Reason, string[] TargetPath) MediatedMount(
        _IKernelState kernel,
        _IVProcess process,
        string[] mountPointRel)
    {
        RequireKernel(kernel, nameof(kernel));
        RequireProcess(process, kernel.dtor_authorityGen, nameof(process));
        var rel = ToDafnyPath(mountPointRel);
        Require(__default.IsWalkablePath(rel), nameof(mountPointRel), "a walked name holds '/' or NUL");

        var result = __default.MediatedMount(kernel, process, rel);
        _IDispatchVerdict verdict = result.dtor__0;
        string[] target = FromDafnyPath(result.dtor__1);
        return verdict.is_Allow
            ? (true, null, target)
            : (false, verdict.dtor_reason.ToVerbatimString(false), target);
    }

    private static void RequireKernel(_IKernelState kernel, string name)
    {
        ArgumentNullException.ThrowIfNull(kernel, name);
        _IExportLimits l = kernel.dtor_limits;
        Require(
            kernel.dtor_authorityGen.Sign >= 0 && l.dtor_maxSessions.Sign >= 0 && l.dtor_fidsPerSession.Sign >= 0 &&
            l.dtor_requestsPerSession.Sign >= 0 && l.dtor_maxMessageSize.Sign >= 0 && __default.ValidKernel(kernel),
            name,
            "the kernel state is not valid");
    }

    private static void RequireProcess(_IVProcess process, BigInteger authorityGen, string name)
    {
        ArgumentNullException.ThrowIfNull(process, name);
        Require(
            process.dtor_pid.Sign >= 0 && process.dtor_parentPid.Sign >= 0 && process.dtor_policyGen.Sign >= 0 &&
            __default.ValidProcess(process, authorityGen),
            name,
            "the process is not valid under the current policy generation");
    }

    private static void RequireNat(long value, string name)
    {
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(name, value, "a count is negative");
        }
    }

    private static void Require(bool condition, string name, string why)
    {
        if (!condition)
        {
            throw new ArgumentException(why, name);
        }
    }

    private static bool HasLoneSurrogate(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(s[i]))
            {
                return true;
            }
        }

        return false;
    }
}
