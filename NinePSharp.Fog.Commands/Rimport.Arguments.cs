using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Commands;

// rimport's argv and the strings it builds, apart from the connection, so each is tested without a
// live rcpu service.
public static partial class Rimport
{
    // ARGBEGIN's flags as data: each letter's one action, so the parser itself is only the walk.
    private static readonly Dictionary<char, Action<Arguments, State>> FlagActions = new()
    {
        ['a'] = (_, state) => state.Flag |= MountFlags.After,
        ['b'] = (_, state) => state.Flag |= MountFlags.Before,
        ['c'] = (_, state) => state.Flag |= MountFlags.Create,
        ['C'] = (_, state) => state.Flag |= MountFlags.Cache,
        ['n'] = (_, _) => { },
        ['q'] = (_, state) => state.Quiet = true,
        ['s'] = (arguments, state) => state.Service = Value(arguments, state, ServiceName),
        ['u'] = (arguments, state) => state.User = Value(arguments, state, null),
        ['k'] = (arguments, state) => state.Keyspec = Value(arguments, state, null),
        ['p'] = (_, state) => state.Aan = true,
        ['t'] = (arguments, state) => state.Timeout = TimeoutValue(arguments, state),
    };

    // ARGBEGIN's flags, the mount order, and the host, tree and mount point.
    internal static Options Parse(IReadOnlyList<string> argv)
    {
        var arguments = new Arguments(argv);
        var state = new State();
        foreach (char c in arguments.Flags())
        {
            if (FlagActions.TryGetValue(c, out Action<Arguments, State>? action))
            {
                action(arguments, state);
            }
            else
            {
                state.Usage = true;
            }
        }

        IReadOnlyList<string> rest = arguments.Rest();
        if (rest.Count is not (2 or 3) || (state.Flag & (MountFlags.After | MountFlags.Before)) == (MountFlags.After | MountFlags.Before))
        {
            state.Usage = true;
        }

        string host = rest.Count >= 1 ? rest[0] : string.Empty;
        string tree = rest.Count >= 2 ? rest[1] : string.Empty;
        string mountPoint = rest.Count == 3 ? rest[2] : tree;
        return new Options(state.Flag, state.Quiet, state.Aan, state.Service, state.User, state.Keyspec, state.Timeout, host, tree, mountPoint, state.Usage);
    }

    // The last element of -s's name, as rimport names the /srv file.
    internal static string ServiceName(string service)
    {
        int slash = service.LastIndexOf('/');
        return slash < 0 ? service : service[(slash + 1)..];
    }

    // auth_proxy's key: proto and role, then the user and any key pattern given.
    internal static string Keys(string user, string keyspec)
    {
        string keys = "proto=p9any role=client";
        if (user.Length != 0)
        {
            keys += $" user={user}";
        }

        if (keyspec.Length != 0)
        {
            keys += $" {keyspec}";
        }

        return keys;
    }

    // The script sent to rcpu: run exportfs on the tree, rc-quoted.
    internal static string Script(string tree) => $"exec /bin/exportfs -r {Quote(tree)}\n";

    // rc's own quoting: a word in single quotes, a quote doubled inside.
    internal static string Quote(string word)
        => word.Length == 0 || word.Any(c => c <= ' ' || "`^#*[]=|\\?${}()'<>&;".Contains(c, StringComparison.Ordinal))
            ? $"'{word.Replace("'", "''", StringComparison.Ordinal)}'"
            : word;

    private static string Value(Arguments arguments, State state, Func<string, string>? map)
    {
        string? value = arguments.Value();
        if (value is null)
        {
            state.Usage = true;
            return string.Empty;
        }

        return map is null ? value : map(value);
    }

    private static int TimeoutValue(Arguments arguments, State state)
    {
        string? value = arguments.Value();
        if (value is null)
        {
            state.Usage = true;
            return 0;
        }

        _ = int.TryParse(value, out int timeout);
        return timeout;
    }

    private sealed class State
    {
        public MountFlags Flag { get; set; } = MountFlags.Replace;

        public bool Quiet { get; set; }

        public bool Aan { get; set; }

        public bool Usage { get; set; }

        public string Service { get; set; } = string.Empty;

        public string User { get; set; } = string.Empty;

        public string Keyspec { get; set; } = string.Empty;

        public int Timeout { get; set; }
    }
}
