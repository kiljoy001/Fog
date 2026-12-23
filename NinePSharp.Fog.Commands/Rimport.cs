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
public static class Rimport
{
    private const string Usage = "usage: rimport [-abcCnq] [-s name] [-u user] [-k keypattern] [-p] [-t timeout] host tree [mountpoint]\n";

    public static async Task MainAsync(Process process, IReadOnlyList<string> argv)
    {
        var arguments = new Arguments(argv);
        MountFlags flag = MountFlags.Replace;
        bool qflag = false, aan = false;
        string sname = string.Empty, user = string.Empty, keyspec = string.Empty;
        int timeout = 0;
        foreach (char c in arguments.Flags())
        {
            switch (c)
            {
                case 'a':
                    flag |= MountFlags.After;
                    break;
                case 'b':
                    flag |= MountFlags.Before;
                    break;
                case 'c':
                    flag |= MountFlags.Create;
                    break;
                case 'C':
                    flag |= MountFlags.Cache;
                    break;
                case 'n':
                    break;
                case 'q':
                    qflag = true;
                    break;
                case 's':
                    string service = arguments.Value() ?? await UsageAsync(process);
                    int slash = service.LastIndexOf('/');
                    sname = slash < 0 ? service : service[(slash + 1)..];
                    break;
                case 'u':
                    user = arguments.Value() ?? await UsageAsync(process);
                    break;
                case 'k':
                    keyspec = arguments.Value() ?? await UsageAsync(process);
                    break;
                case 'p':
                    aan = true;
                    break;
                case 't':
                    _ = int.TryParse(arguments.Value() ?? await UsageAsync(process), out timeout);
                    break;
                default:
                    await UsageAsync(process);
                    break;
            }
        }

        IReadOnlyList<string> rest = arguments.Rest();
        if (rest.Count is not (2 or 3)
            || (flag & (MountFlags.After | MountFlags.Before)) == (MountFlags.After | MountFlags.Before))
        {
            await UsageAsync(process);
        }

        if (aan)
        {
            await FailAsync(process, qflag, "rimport: -p: aan is not in this Fog", "aan");
        }

        string host = rest[0];
        string tree = rest[1];
        string mountPoint = rest.Count == 3 ? rest[2] : tree;

        using var deadline = timeout > 0 ? new CancellationTokenSource(TimeSpan.FromSeconds(timeout)) : new CancellationTokenSource();
        CancellationToken cancellationToken = deadline.Token;

        int data;
        try
        {
            data = await Net.DialAsync(process, Net.Netmkaddr(host, "tcp", "rcpu"));
        }
        catch (SyscallException error)
        {
            await FailAsync(process, qflag, $"rimport: dial {host}: {error.Message}", $"dial: {error.Message}");
            return;
        }

        string keys = "proto=p9any role=client";
        if (user.Length != 0)
        {
            keys += $" user={user}";
        }

        if (keyspec.Length != 0)
        {
            keys += $" {keyspec}";
        }

        AuthInfo ai;
        try
        {
            ai = await Libauth.AuthProxyAsync(process, data, null, keys);
        }
        catch (SyscallException error)
        {
            await process.CloseAsync(data);
            await FailAsync(process, qflag, $"rimport: auth_proxy: {error.Message}", "auth_proxy");
            return;
        }

        Process holder = process.ForkProcess(
            RforkFlags.Proc | RforkFlags.Fdg | RforkFlags.Nameg,
            child => Task.Delay(Timeout.Infinite));
        var transport = new Fdstream(process, data) { Reader = holder, Writer = holder };
        Stream conversation;
        try
        {
            conversation = await P9PskTls.ConnectAsync(transport, ai.Secret, cancellationToken);
        }
        catch (Exception error) when (error is IOException or Org.BouncyCastle.Tls.TlsException or OperationCanceledException)
        {
            holder.Kill();
            await process.CloseAsync(data);
            await FailAsync(process, qflag, $"rimport: tls: {error.Message}", "tls");
            return;
        }

        string script = $"exec /bin/exportfs -r {Quote(tree)}\n";
        byte[] bytes = Encoding.UTF8.GetBytes(script);
        try
        {
            await conversation.WriteAsync(Encoding.UTF8.GetBytes($"{bytes.Length,7}\n"), cancellationToken);
            await conversation.WriteAsync(bytes, cancellationToken);
            await conversation.FlushAsync(cancellationToken);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException)
        {
            await process.CloseAsync(data);
            await FailAsync(process, qflag, $"rimport: sendscript: {error.Message}", "sendscript");
            return;
        }

        int sfd = process.InstallStream(conversation);
        if (sname.Length != 0)
        {
            try
            {
                await PostAsync(process, $"/srv/{sname}", sfd);
            }
            catch (SyscallException error)
            {
                holder.Kill();
                await process.CloseAsync(sfd);
                await FailAsync(process, qflag, $"rimport: {error.Message}", "srv");
                return;
            }
        }

        try
        {
            await process.MountAsync(sfd, -1, mountPoint, flag, string.Empty);
        }
        catch (SyscallException error)
        {
            await FailAsync(process, qflag, $"rimport {host} {tree}: mount failed: {error.Message}", "mount");
        }

        process.Exits(null);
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

    // rc's own quoting: a word in single quotes, a quote doubled inside.
    private static string Quote(string word)
        => word.Length == 0 || word.Any(c => c <= ' ' || "`^#*[]=|\\?${}()'<>&;".Contains(c, StringComparison.Ordinal))
            ? $"'{word.Replace("'", "''", StringComparison.Ordinal)}'"
            : word;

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
}
