using System.Globalization;
using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Commands;

// srv(1), as 9front's srv.c: dial a machine's 9P service, post the connection in /srv, and,
// with -m or a mount flag, mount it.  The address takes the defaults netmkaddr(2) gives it:
// a bare name is net!name!9fs, and net!name is net!name!9fs.  9fs is srv -m, as 9front's
// /rc/bin/9fs runs it for a host that names no partition or special service.
public static class SrvCommand
{
    private const string Usage = "usage: srv [-abcCemnNq] [-s seconds] [net!]system[!service] [srvname [mtpt]]\n";
    private const string Usage9fs = "usage: 9fs [net!]system [mountpoint]\n";

    public static async Task MainAsync(Process process, IReadOnlyList<string> argv)
    {
        bool ninefs = argv.Count > 0 && string.Equals(Path.GetFileName(argv[0]), "9fs", StringComparison.Ordinal);
        if (ninefs)
        {
            argv = Ninefs(argv);
        }

        var arguments = new Arguments(argv);
        Options options = await FlagsAsync(process, arguments);
        MountFlags flag = options.Flag;
        bool domount = options.Domount, reallymount = options.Reallymount, doexec = options.Doexec, asnone = options.Asnone, noauth = options.Noauth;
        int sleeptime = options.Sleeptime;
        IReadOnlyList<string> rest = arguments.Rest();
        if (rest.Count is < 1 or > 3
            || (flag & (MountFlags.After | MountFlags.Before)) == (MountFlags.After | MountFlags.Before))
        {
            await UsageAsync(process, ninefs);
        }

        string dest = rest[0];
        string srv;
        string mountPoint;
        switch (rest.Count)
        {
            case 1:
                srv = "/srv/" + LastElement(dest);
                mountPoint = "/n/" + AfterNetwork(dest);
                break;
            case 2:
                srv = "/srv/" + rest[1];
                mountPoint = "/n/" + AfterNetwork(dest);
                break;
            default:
                domount = true;
                reallymount = true;
                srv = "/srv/" + rest[1];
                mountPoint = rest[2];
                break;
        }

        // Stryker disable once Update : a retry is allowed only from attempt 1; any other value of attempt takes the failure path, so increment and decrement are equivalent
        for (int attempt = 1; ; attempt++)
        {
            // Stryker disable once Unary : every path that reaches post or mount assigns fd first
            int fd = -1;
            bool mounted = false;
            if (await ExistsAsync(process, srv))
            {
                if (domount)
                {
                    try
                    {
                        fd = await process.OpenAsync(srv, NinePConstants.ORDWR);
                        mounted = true;
                    }
                    catch (SyscallException)
                    {
                        await process.RemoveAsync(srv);
                    }
                }
                else
                {
                    await SayAsync(process, $"srv: {srv} already exists\n");
                    process.Exits(null);
                }
            }

            if (!mounted)
            {
                try
                {
                    fd = doexec
                        ? await ConnectCommandAsync(process, dest)
                        : await Net.DialAsync(process, DialAddress(dest));
                }
                catch (SyscallException error)
                {
                    await FailAsync(process, $"srv: dial {dest}: {error.Message}", "dial");
                }

                if (sleeptime != 0)
                {
                    await SayAsync(process, "sleep...\n");
                    await Task.Delay(sleeptime * 1000);
                }

                try
                {
                    await PostAsync(process, srv, fd);
                }
                catch (SyscallException error)
                {
                    await FailAsync(process, $"srv {dest}: {error.Message}", "srv: error");
                }
            }

            if (!domount || !reallymount)
            {
                process.Exits(null);
            }

            if (asnone)
            {
                await BecomeNoneAsync(process);
            }

            try
            {
                if (noauth)
                {
                    await process.MountAsync(fd, -1, mountPoint, flag, string.Empty);
                }
                else
                {
                    await Amount0Async(process, fd, mountPoint, flag);
                }
            }
            catch (SyscallException error)
            {
                if (attempt == 1 && IsHangup(error.Message))
                {
                    await process.RemoveAsync(srv);
                    continue;
                }

                await FailAsync(process, $"srv {dest}: mount failed: {error.Message}", "mount");
            }

            process.Exits(null);
        }
    }

    // ARGBEGIN's flags: the mount flags set their own order, -m mounts, -q mounts what it posted
    // without mounting, -e runs the address as a command, -N is -n as none, and -s sleeps.
    internal static Options ParseFlags(Arguments arguments)
    {
        MountFlags flag = MountFlags.Replace;
        bool domount = false, reallymount = false, doexec = false, asnone = false, noauth = false, usage = false;
        int sleeptime = 0;
        foreach (char c in arguments.Flags())
        {
            switch (c)
            {
                case 'a':
                    flag |= MountFlags.After;
                    domount = true;
                    reallymount = true;
                    break;
                case 'b':
                    flag |= MountFlags.Before;
                    domount = true;
                    reallymount = true;
                    break;
                case 'c':
                    flag |= MountFlags.Create;
                    domount = true;
                    reallymount = true;
                    break;
                case 'C':
                    flag |= MountFlags.Cache;
                    domount = true;
                    reallymount = true;
                    break;
                case 'e':
                    doexec = true;
                    break;
                case 'm':
                    domount = true;
                    reallymount = true;
                    break;
                case 'N':
                    asnone = true;
                    noauth = true;
                    break;
                case 'n':
                    noauth = true;
                    break;
                case 'q':
                    domount = true;
                    reallymount = false;
                    break;
                case 'r':
                    break;
                case 's':
                    string? seconds = arguments.Value();
                    if (seconds is null)
                    {
                        usage = true;
                    }
                    else
                    {
                        _ = int.TryParse(seconds, NumberStyles.Integer, CultureInfo.InvariantCulture, out sleeptime);
                    }

                    break;
                default:
                    usage = true;
                    break;
            }
        }

        return new Options(flag, domount, reallymount, doexec, asnone, noauth, sleeptime, usage);
    }

    internal static string DialAddress(string dest)
        => Net.Netmkaddr(dest, null, "9fs");

    // 9fs's generic case: 9fs host is srv -m host, and 9fs host mtpt is srv -m host host mtpt.
    private static IReadOnlyList<string> Ninefs(IReadOnlyList<string> argv)
    {
        IReadOnlyList<string> rest = argv.Skip(1).ToArray();
        return rest.Count switch
        {
            1 => ["srv", "-m", rest[0]],
            2 => ["srv", "-m", rest[0], rest[0], rest[1]],
            _ => argv,
        };
    }

    private static async Task<Options> FlagsAsync(Process process, Arguments arguments)
    {
        Options options = ParseFlags(arguments);
        if (options.Usage)
        {
            await UsageAsync(process, false);
        }

        return options;
    }

    // amount: fauth, and if the server gave an auth file, factotum proxied through it as the
    // client; then the mount, authenticated by it, and the auth file closed.
    private static async Task Amount0Async(Process process, int fd, string mountPoint, MountFlags flags)
    {
        int afd;
        try
        {
            afd = await process.FauthAsync(fd, string.Empty);
        }
        catch (SyscallException)
        {
            await process.MountAsync(fd, -1, mountPoint, flags, string.Empty);
            return;
        }

        // Stryker disable once Block : the authenticated afid path needs a live p9any factotum exchange outside this kernel harness
        try
        {
            // Stryker disable once Statement, String : the authenticated afid path needs a live p9any factotum exchange outside this kernel harness
            await Libauth.AuthProxyAsync(process, afd, null, "proto=p9any role=client");
        }

        // Stryker disable once Block : a factotum exchange reaching auth_proxy's error report needs a live p9any server
        catch (SyscallException error)
        {
            // Stryker disable once Statement, String : a factotum exchange reaching auth_proxy's error report needs a live p9any server
            await SayAsync(process, $"srv: auth_proxy: {error.Message}\n");
        }

        // Stryker disable once Block : mounting with an authenticated afid needs a live p9any server
        try
        {
            // Stryker disable once Statement, String : mounting with an authenticated afid needs a live p9any server
            await process.MountAsync(fd, afd, mountPoint, flags, string.Empty);
        }

        // Stryker disable once Block : the afid branch is exercised only with a live p9any server; the close still pairs with that mount
        finally
        {
            // Stryker disable once Statement : the afid branch is exercised only with a live p9any server; the close still pairs with that mount
            await process.CloseAsync(afd);
        }
    }

    // connectcmd: the command is the server, run with a pipe for its standard input and output.
    private static async Task<int> ConnectCommandAsync(Process process, string command)
    {
        (int first, int second) = await process.PipeAsync();
        process.Fork(
            RforkFlags.Proc | RforkFlags.Fdg,
            async child =>
            {
                await child.DupAsync(first, 0);
                await child.DupAsync(first, 1);
                await child.CloseAsync(first);
                await child.CloseAsync(second);
                await child.ExecAsync("/bin/rc", ["rc", "-c", command]);
            });
        await process.CloseAsync(first);
        return second;
    }

    // post: the fd's number written in a new /srv file.
    private static async Task PostAsync(Process process, string srv, int fd)
    {
        int f;
        try
        {
            f = await process.CreateAsync(srv, NinePConstants.OWRITE, 0b110_110_110);
        }
        catch (SyscallException error)
        {
            throw new SyscallException($"create({srv}): {error.Message}");
        }

        try
        {
            await process.WriteAsync(f, Encoding.UTF8.GetBytes(fd.ToString(CultureInfo.InvariantCulture)));
        }
        catch (SyscallException error)
        {
            throw new SyscallException($"write: {error.Message}");
        }
        finally
        {
            await process.CloseAsync(f);
        }
    }

    // procsetuser of none, which writes #c/user, which Fog, naming no devices by #, binds on /dev.
    private static async Task BecomeNoneAsync(Process process)
    {
        try
        {
            int user = await process.OpenAsync("/dev/user", NinePConstants.OWRITE);
            await process.WriteAsync(user, "none"u8.ToArray());
            await process.CloseAsync(user);
        }
        catch (SyscallException error)
        {
            await FailAsync(process, $"srv: can't become none: {error.Message}", "becomenone");
        }
    }

    private static async Task<bool> ExistsAsync(Process process, string path)
    {
        try
        {
            await process.StatAsync(path);
            return true;
        }
        catch (SyscallException)
        {
            return false;
        }
    }

    private static string LastElement(string address)
        => address[(address.LastIndexOf('/') + 1)..];

    // srv.c's p2: the name after the first bang, or the whole address.
    private static string AfterNetwork(string address)
        => address[(address.IndexOf('!') + 1)..];

    private static bool IsHangup(string message)
        => message.Contains("Hangup", StringComparison.Ordinal)
            || message.Contains("hungup", StringComparison.Ordinal)
            || message.Contains("timed out", StringComparison.Ordinal);

    // fprint(2): the message, or nothing when descriptor 2 is not open, as 9front's write fails.
    private static async Task SayAsync(Process process, string message)
    {
        try
        {
            await process.WriteAsync(2, Encoding.UTF8.GetBytes(message));
        }
        catch (SyscallException)
        {
        }
    }

    private static async Task FailAsync(Process process, string message, string status)
    {
        await SayAsync(process, message + "\n");
        process.Exits(status);
    }

    private static async Task<string> UsageAsync(Process process, bool ninefs)
    {
        await SayAsync(process, ninefs ? Usage9fs : Usage);
        process.Exits("usage");
        return default!;
    }

    internal readonly record struct Options(
        MountFlags Flag,
        bool Domount,
        bool Reallymount,
        bool Doexec,
        bool Asnone,
        bool Noauth,
        int Sleeptime,
        bool Usage);
}
