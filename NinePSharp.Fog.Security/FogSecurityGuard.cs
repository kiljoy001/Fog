using System.Numerics;
using Dafny;
using FogSecurity;

namespace NinePSharp.Fog.Security;

/// <summary>
/// C# facade over the Dafny-verified <c>FogSecurity</c> TCB for vNamespaces, vProcesses, and vKernel.
/// </summary>
public static class FogSecurityGuard
{
    public static ISequence<ISequence<Dafny.Rune>> ToDafnyPath(params string[] segments)
    {
        ISequence<Dafny.Rune>[] items = new ISequence<Dafny.Rune>[segments.Length];
        for (int i = 0; i < segments.Length; i++)
        {
            items[i] = Sequence<Dafny.Rune>.UnicodeFromString(segments[i]);
        }

        return Sequence<ISequence<Dafny.Rune>>.FromArray(items);
    }

    public static string[] FromDafnyPath(ISequence<ISequence<Dafny.Rune>> path)
    {
        string[] result = new string[path.Count];
        for (int i = 0; i < path.Count; i++)
        {
            result[i] = path.Select(i).ToVerbatimString(false);
        }

        return result;
    }

    public static string[] ResolveConfined(string[] root, string[] baseDir, string[] relative)
    {
        ISequence<ISequence<Dafny.Rune>> resolved = __default.ResolveConfined(
            ToDafnyPath(root),
            ToDafnyPath(baseDir),
            ToDafnyPath(relative));
        return FromDafnyPath(resolved);
    }

    public static bool CheckExportAdmission(
        int negotiatedSize,
        int fids,
        int pending,
        int flushes,
        bool expired,
        int maxSessions,
        int fidsPerSession,
        int requestsPerSession,
        int maxMessageSize,
        int msgSize,
        bool isFlush,
        bool allocatesNewFid,
        out string? rejectionReason)
    {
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
        return __default.RforkProcess(
            parent,
            new BigInteger(childPid),
            ToDafnyPath(subRootRel),
            requestedCap,
            addNomnt,
            new BigInteger(authorityGen));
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
        var result = __default.MediatedOpen(
            kernel,
            process,
            ToDafnyPath(currentDir),
            ToDafnyPath(relTarget),
            needRead,
            needWrite,
            needExec);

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
        var result = __default.MediatedMount(
            kernel,
            process,
            ToDafnyPath(mountPointRel));

        _IDispatchVerdict verdict = result.dtor__0;
        string[] target = FromDafnyPath(result.dtor__1);
        return verdict.is_Allow
            ? (true, null, target)
            : (false, verdict.dtor_reason.ToVerbatimString(false), target);
    }
}
