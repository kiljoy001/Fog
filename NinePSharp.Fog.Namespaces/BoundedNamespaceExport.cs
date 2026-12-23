using System.Security.Cryptography.X509Certificates;
using NinePSharp.Constants;
using NinePSharp.Fog.Security;
using NinePSharp.Interfaces;
using NinePSharp.Messages;
using NinePSharp.Parser;
using NinePSharp.Server;

namespace NinePSharp.Fog.Namespaces;

/// <summary>
/// Applies the Fog export bounds around another 9P dispatcher: sessions, fids per session,
/// outstanding requests (with one reserved flush slot), negotiated message size and session
/// lifetime. Rejections use the control export's error names and never reach the inner dispatcher.
/// </summary>
public sealed class BoundedNamespaceExport : INinePFSDispatcher, INinePSessionLifecycle
{
    private readonly object gate = new();
    private readonly Dictionary<string, Session> sessions = new(StringComparer.Ordinal);
    private readonly INinePFSDispatcher inner;
    private readonly FogNamespaceLimits limits;
    private readonly TimeProvider time;

    /// <summary>Initializes a new instance of the <see cref="BoundedNamespaceExport"/> class. It wraps a dispatcher with the given bounds.</summary>
    public BoundedNamespaceExport(INinePFSDispatcher inner, FogNamespaceLimits limits, TimeProvider? time = null)
    {
        this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        ArgumentNullException.ThrowIfNull(limits);
        if (limits.Sessions <= 0 || limits.FidsPerSession <= 0 || limits.RequestsPerSession <= 0 ||
            limits.MessageSize < 256 || limits.MessageSize > int.MaxValue || limits.SessionLifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(limits));
        }

        this.limits = limits;
        this.time = time ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async Task<object> DispatchAsync(string sessionId, NinePMessage message, NinePDialect dialect, X509Certificate2? certificate = null)
    {
        ISerializable? request = Payload(message);
        if (request is null)
        {
            return new Rerror(NinePConstants.NoTag, "invalid-request");
        }

        if (request is Tversion version)
        {
            return await VersionAsync(sessionId, version, dialect, certificate);
        }

        Session session;
        uint? newFid;
        lock (gate)
        {
            if (!sessions.TryGetValue(sessionId, out session!) || session.MessageSize == 0)
            {
                return new Rerror(request.Tag, "not-ready");
            }

            if (request.Tag == NinePConstants.NoTag)
            {
                return new Rerror(request.Tag, "invalid-request");
            }

            bool flush = request is Tflush;

            // A fid is held from admission until its reply, as FogSecurity's AdmitRequest counts it.
            newFid = NewFid(request) is uint fid && !session.Fids.Contains(fid) && !session.Reserved.Contains(fid) ? fid : null;

            if (!FogSecurityGuard.CheckExportAdmission(
                negotiatedSize: session.MessageSize,
                fids: session.Fids.Count + session.Reserved.Count,
                pending: session.Pending,
                flushes: session.Flushes,
                expired: Expired(session),
                maxSessions: limits.Sessions,
                fidsPerSession: limits.FidsPerSession,
                requestsPerSession: limits.RequestsPerSession,
                maxMessageSize: limits.MessageSize,
                msgSize: request.Size,
                isFlush: flush,
                allocatesNewFid: newFid is not null,
                out string? rejectionReason))
            {
                // Stryker disable once String : the guard gives every refusal the verdict's reason, so the reason is never null here; this coalesce is the nullable guard
                return new Rerror(request.Tag, rejectionReason ?? "denied");
            }

            session.Pending++;
            if (flush)
            {
                session.Flushes++;
            }

            if (newFid is uint reserved)
            {
                session.Reserved.Add(reserved);
            }
        }

        object? response = null;
        try
        {
            response = await inner.DispatchAsync(sessionId, message, dialect, certificate);
            return response;
        }
        finally
        {
            lock (gate)
            {
                if (response is not null)
                {
                    Account(session, request, response);
                }

                session.Pending--;
                if (request is Tflush)
                {
                    session.Flushes--;
                }

                if (newFid is uint held)
                {
                    session.Reserved.Remove(held);
                }
            }
        }
    }

    /// <inheritdoc/>
    public async Task CloseSessionAsync(string sessionId)
    {
        lock (gate)
        {
            if (!sessions.Remove(sessionId))
            {
                return;
            }
        }

        if (inner is INinePSessionLifecycle lifecycle)
        {
            await lifecycle.CloseSessionAsync(sessionId);
        }
    }

    private static uint? NewFid(ISerializable request) => request switch
    {
        Tauth auth => auth.Afid,
        Tattach attach => attach.Fid,
        Twalk walk when walk.NewFid != walk.Fid => walk.NewFid,
        _ => null,
    };

    private static void Account(Session session, ISerializable request, object response)
    {
        switch (request)
        {
            case Tauth auth when response is Rauth:
                session.Fids.Add(auth.Afid);
                break;
            case Tattach attach when response is Rattach:
                session.Fids.Add(attach.Fid);
                break;

            // A partial walk does not establish newfid (walk(5)).
            case Twalk walk when response is Rwalk walked && walked.Wqid.Length == walk.Wname.Length:
                session.Fids.Add(walk.NewFid);
                break;
            case Tclunk clunk when response is Rclunk:
                session.Fids.Remove(clunk.Fid);
                break;

            // remove(5): the fid is clunked whether or not the remove succeeds.
            case Tremove remove:
                session.Fids.Remove(remove.Fid);
                break;
        }
    }

    private static ISerializable? Payload(NinePMessage message) => message switch
    {
        NinePMessage.MsgTversion m => m.Item, NinePMessage.MsgTauth m => m.Item, NinePMessage.MsgTattach m => m.Item,
        NinePMessage.MsgTflush m => m.Item, NinePMessage.MsgTwalk m => m.Item, NinePMessage.MsgTopen m => m.Item,
        NinePMessage.MsgTcreate m => m.Item, NinePMessage.MsgTread m => m.Item, NinePMessage.MsgTwrite m => m.Item,
        NinePMessage.MsgTclunk m => m.Item, NinePMessage.MsgTremove m => m.Item, NinePMessage.MsgTstat m => m.Item,
        NinePMessage.MsgTwstat m => m.Item, _ => null,
    };

    private async Task<object> VersionAsync(string sessionId, Tversion request, NinePDialect dialect, X509Certificate2? certificate)
    {
        Session session;
        lock (gate)
        {
            if (!sessions.TryGetValue(sessionId, out session!))
            {
                if (sessions.Count >= limits.Sessions)
                {
                    return new Rerror(request.Tag, "limit");
                }

                session = new Session(time.GetTimestamp());
                sessions.Add(sessionId, session);
            }

            if (Expired(session))
            {
                return new Rerror(request.Tag, "denied");
            }

            // version(5) aborts the session's outstanding state; its lifetime does not restart.
            session.Fids.Clear();
            session.MessageSize = 0;
        }

        var clamped = new Tversion(request.Tag, Math.Min(request.MSize, limits.MessageSize), request.Version);
        object response = await inner.DispatchAsync(sessionId, NinePMessage.NewMsgTversion(clamped), dialect, certificate);
        if (response is Rversion accepted)
        {
            lock (gate)
            {
                session.MessageSize = Math.Min(accepted.MSize, clamped.MSize);
            }
        }

        return response;
    }

    private bool Expired(Session session) => time.GetElapsedTime(session.Created) >= limits.SessionLifetime;

    private sealed class Session(long created)
    {
        internal long Created { get; } = created;

        internal HashSet<uint> Fids { get; } = new();

        internal HashSet<uint> Reserved { get; } = new();

        internal uint MessageSize { get; set; }

        internal int Pending { get; set; }

        internal int Flushes { get; set; }
    }
}
