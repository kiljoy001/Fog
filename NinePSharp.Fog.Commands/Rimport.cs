using System.Text;
using Dp9ik.Tls;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Commands;

// rimport(1), as 9front's /rc/bin/rimport: connect to a machine's rcpu service with
// rconnect's protocol, send it a script that runs exportfs on the tree, and mount the
// resulting 9P conversation.  The mount is unauthenticated: tlssrv authenticated the
// call and exportfs serves as the user it became.
public static partial class Rimport
{
    private const string Usage = "usage: rimport [-abcCnq] [-s name] [-u user] [-k keypattern] [-p] [-t timeout] host tree [mountpoint]\n";

    internal interface IRimportTransport
    {
        Task<int> DialAsync(Process process, string address);

        Task<AuthInfo> AuthenticateAsync(Process process, int data, string keys);

        Task<Stream> StartTlsAsync(Process process, int data, Process holder, byte[] secret, CancellationToken cancellationToken);

        Task MountAsync(Process process, int fd, string mountPoint, MountFlags flags);
    }

    public static Task MainAsync(Process process, IReadOnlyList<string> argv)
        => MainAsync(process, argv, RealTransport.Instance);

    // The command with its connection steps injected, so a test drives the whole of it without a
    // network or a factotum.
    internal static async Task MainAsync(Process process, IReadOnlyList<string> argv, IRimportTransport transport)
    {
        Options options = Parse(argv);
        if (!await CheckAsync(process, options))
        {
            return;
        }

        using var deadline = options.Timeout > 0 ? new CancellationTokenSource(TimeSpan.FromSeconds(options.Timeout)) : new CancellationTokenSource();
        Session? session = await ConnectAsync(process, options, transport, deadline.Token);
        if (session is not null)
        {
            await ServeAsync(process, options, session, transport, deadline.Token);
        }

        process.Exits(null);
    }

    // Usage and -p end the command before any connection; both exit, so this only returns true for
    // a command that can go on.
    private static async Task<bool> CheckAsync(Process process, Options options)
    {
        if (options.Usage)
        {
            await UsageAsync(process);
        }

        if (options.Aan)
        {
            await FailAsync(process, options.Quiet, "rimport: -p: aan is not in this Fog", "aan");
        }

        return true;
    }

    // Dial, authenticate through factotum, and start TLS on the connection; null when one of the
    // three failed and has already printed rimport's message.
    private static async Task<Session?> ConnectAsync(
        Process process,
        Options options,
        IRimportTransport transport,
        CancellationToken cancellationToken)
    {
        int data = await DialAsync(process, options, transport);
        if (data < 0)
        {
            return null;
        }

        AuthInfo? ai = await AuthenticateAsync(process, options, data, transport);
        if (ai is null)
        {
            return null;
        }

        Process holder = process.ForkProcess(
            RforkFlags.Proc | RforkFlags.Fdg | RforkFlags.Nameg,
            child => Task.Delay(System.Threading.Timeout.Infinite));
        Stream? conversation = await StartTlsAsync(process, options, data, holder, ai.Secret, transport, cancellationToken);
        return conversation is null ? null : new Session(holder, data, conversation);
    }

    private static async Task<int> DialAsync(Process process, Options options, IRimportTransport transport)
    {
        try
        {
            return await transport.DialAsync(process, Net.Netmkaddr(options.Host, "tcp", "rcpu"));
        }
        catch (SyscallException error)
        {
            await FailAsync(process, options.Quiet, $"rimport: dial {options.Host}: {error.Message}", $"dial: {error.Message}");
            return -1;
        }
    }

    private static async Task<AuthInfo?> AuthenticateAsync(Process process, Options options, int data, IRimportTransport transport)
    {
        try
        {
            return await transport.AuthenticateAsync(process, data, Keys(options.User, options.Keyspec));
        }
        catch (SyscallException error)
        {
            await process.CloseAsync(data);
            await FailAsync(process, options.Quiet, $"rimport: auth_proxy: {error.Message}", "auth_proxy");
            return null;
        }
    }

    private static async Task<Stream?> StartTlsAsync(
        Process process,
        Options options,
        int data,
        Process holder,
        byte[] secret,
        IRimportTransport transport,
        CancellationToken cancellationToken)
    {
        try
        {
            return await transport.StartTlsAsync(process, data, holder, secret, cancellationToken);
        }
        catch (Exception error) when (TlsFailure(error))
        {
            holder.Kill();
            await process.CloseAsync(data);
            await FailAsync(process, options.Quiet, $"rimport: tls: {error.Message}", "tls");
            return null;
        }
    }

    private static bool TlsFailure(Exception error)
        => error is IOException or OperationCanceledException or Org.BouncyCastle.Tls.TlsException;

    // The script, the /srv post and the mount, in rimport's order; a failed step has printed its
    // message and ends the command.
    private static async Task ServeAsync(
        Process process,
        Options options,
        Session session,
        IRimportTransport transport,
        CancellationToken cancellationToken)
    {
        if (!await SendScriptAsync(process, options, session, cancellationToken))
        {
            return;
        }

        int sfd = process.InstallStream(session.Conversation);
        if (!await PostServiceAsync(process, options, session, sfd))
        {
            return;
        }

        await MountAsync(process, options, sfd, transport);
    }

    private static async Task<bool> SendScriptAsync(Process process, Options options, Session session, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(Script(options.Tree));
        try
        {
            await session.Conversation.WriteAsync(Encoding.UTF8.GetBytes($"{bytes.Length,7}\n"), cancellationToken);
            await session.Conversation.WriteAsync(bytes, cancellationToken);
            await session.Conversation.FlushAsync(cancellationToken);
            return true;
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            await process.CloseAsync(session.Data);
            await FailAsync(process, options.Quiet, $"rimport: sendscript: {error.Message}", "sendscript");
            return false;
        }
    }

    private static async Task<bool> PostServiceAsync(Process process, Options options, Session session, int sfd)
    {
        if (options.Service.Length == 0)
        {
            return true;
        }

        try
        {
            await PostAsync(process, $"/srv/{options.Service}", sfd);
            return true;
        }
        catch (SyscallException error)
        {
            session.Holder.Kill();
            await process.CloseAsync(sfd);
            await FailAsync(process, options.Quiet, $"rimport: {error.Message}", "srv");
            return false;
        }
    }

    private static async Task MountAsync(Process process, Options options, int sfd, IRimportTransport transport)
    {
        try
        {
            await transport.MountAsync(process, sfd, options.MountPoint, options.Flag);
        }
        catch (SyscallException error)
        {
            await FailAsync(
                process,
                options.Quiet,
                $"rimport {options.Host} {options.Tree}: mount failed: {error.Message}",
                "mount");
        }
    }

    // post: the fd's number written in a new /srv file, as srv's post does.
    private static async Task PostAsync(Process process, string srv, int fd)
    {
        try
        {
            await process.RemoveAsync(srv);
        }
        catch (SyscallException)
        {
        }

        int file = await process.CreateAsync(srv, NinePConstants.OWRITE, 0b110_110_110);
        try
        {
            await process.WriteAsync(file, Encoding.UTF8.GetBytes(fd.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        finally
        {
            await process.CloseAsync(file);
        }
    }

    private static async Task FailAsync(Process process, bool qflag, string message, string status)
    {
        if (qflag)
        {
            process.Exits(null);
        }

        try
        {
            await process.WriteAsync(2, Encoding.UTF8.GetBytes(message + "\n"));
        }
        catch (SyscallException)
        {
        }

        process.Exits(status);
    }

    private static async Task<string> UsageAsync(Process process)
    {
        try
        {
            await process.WriteAsync(2, Encoding.UTF8.GetBytes(Usage));
        }
        catch (SyscallException)
        {
        }

        process.Exits("usage");
        return default!;
    }

    internal readonly record struct Options(
        MountFlags Flag,
        bool Quiet,
        bool Aan,
        string Service,
        string User,
        string Keyspec,
        int Timeout,
        string Host,
        string Tree,
        string MountPoint,
        bool Usage);

    // The real rcpu connection: Net's dial, factotum's auth proxy, p9psk TLS, and the kernel's mount.
    internal sealed class RealTransport : IRimportTransport
    {
        public static RealTransport Instance { get; } = new();

        public Task<int> DialAsync(Process process, string address) => Net.DialAsync(process, address);

        public Task<AuthInfo> AuthenticateAsync(Process process, int data, string keys)
            => Libauth.AuthProxyAsync(process, data, null, keys);

        public async Task<Stream> StartTlsAsync(
            Process process,
            int data,
            Process holder,
            byte[] secret,
            CancellationToken cancellationToken)
        {
            var stream = new Fdstream(process, data) { Reader = holder, Writer = holder };
            return await P9PskTls.ConnectAsync(stream, secret, cancellationToken);
        }

        public async Task MountAsync(Process process, int fd, string mountPoint, MountFlags flags)
            => await process.MountAsync(fd, -1, mountPoint, flags, string.Empty);
    }

    private sealed record Session(Process Holder, int Data, Stream Conversation);
}
