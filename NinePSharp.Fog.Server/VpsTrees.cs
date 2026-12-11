using System.Text;
using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;
using NinePSharp.Messages;
using NinePSharp.Namespaces;

namespace NinePSharp.Fog.Server;

/// <summary>
/// The vps session tree served to the guest: Fog's host services under
/// <c>host/</c>, the session ram directories under <c>ram/</c>, and the
/// writable trees the guest binds over /home, /tmp, /var and /n.
/// </summary>
public static class VpsTrees
{
    public const string Proof = "fog-vps-ok\n";
    public const string Notice = "fog-vps-ok\n";

    // The guest ram-tree exit test runs this from /n/host; it is a read-only
    // fixture in the Fog tree, not a write API.
    public static readonly string RamTreeTestScript = """
echo first > /home/m1
echo second >> /home/m1
cat /home/m1 > /home/m1.evidence
rm /home/m1
echo first > /tmp/m1
echo second >> /tmp/m1
cat /tmp/m1 > /tmp/m1.evidence
rm /tmp/m1
echo first > /var/m1
echo second >> /var/m1
cat /var/m1 > /var/m1.evidence
rm /var/m1
echo first > /n/m1
echo second >> /n/m1
cat /n/m1 > /n/m1.evidence
rm /n/m1
cat /n/host/proof > /home/nhost.evidence
echo done > /home/m1.done
""" + "\n";

    // The user-drive exit test runs this from /n/host; it is a read-only
    // fixture, not a write API. It assumes the drive already exists.
    public static readonly string DriveTestScript = """
echo first > /n/local/m1
echo second >> /n/local/m1
cat /n/local/m1 > /n/local/m1.evidence
dd -if /n/local/m1 -of /n/local/range -bs 1 -skip 6 -count 6
dd -if /n/local/m1 -of /n/local/write -bs 1 -skip 0 -count 6
dd -if /n/local/write -of /n/local/m1 -bs 1 -seek 0 -count 2
cat /n/local/m1 > /n/local/m1.offset
rm /n/local/m1 /n/local/range /n/local/write
echo done > /n/local/drive.done
""" + "\n";

    private static readonly string[] Directories =
    [
        "host", "host/clip", "host/downloads", "host/fetch", "host/fido",
        "host/ipfs", "host/ipfs/out", "host/net", "host/uploads", "host/usb",
        "host/app", "n", "n/host", "ram", "ram/home", "ram/tmp", "ram/var",
        "ram/n", "ram/n/host", "ram/n/ttf", "ram/n/vp98", "ram/n/o9irc",
        "ram/n/devices",
    ];

    private static readonly string[] Files =
    [
        "host/clock", "host/time", "host/net/status", "host/notice", "host/usb/devices",
        "host/clip/text", "host/clip/inbox.new", "host/downloads/ctl",
        "host/uploads/ctl", "host/fetch/ctl", "host/ready", "n/host/ready",
        "ready", "host/ram-tree-test.rc", "host/drive-test.rc",
    ];

    private static readonly string[] WritableTrees = ["home", "tmp", "var", "n"];

    public static async Task SetupAsync(Process process, string root)
    {
        await CreateAsync(process, root);
        await BindAsync(process, root);
    }

    internal static async Task CreateAsync(Process process, string root)
    {
        await EnsureDirectory(process, root);
        foreach (string directory in Directories)
        {
            await EnsureDirectory(process, Combine(root, directory));
        }

        foreach (string file in Files)
        {
            byte[] content = file switch
            {
                "host/net/status" => "online\n"u8.ToArray(),
                "host/notice" => Encoding.UTF8.GetBytes(Notice),
                "host/ram-tree-test.rc" => Encoding.UTF8.GetBytes(RamTreeTestScript),
                "host/drive-test.rc" => Encoding.UTF8.GetBytes(DriveTestScript),
                _ => [],
            };
            await WriteFile(process, Combine(root, file), content);
        }

        byte[] proof = Encoding.UTF8.GetBytes(Proof);
        await WriteFile(process, Combine(root, "host/proof"), proof);
        await WriteFile(process, Combine(root, "proof"), proof);
    }

    internal static async Task BindAsync(Process process, string root)
    {
        foreach (string name in WritableTrees)
        {
            await EnsureDirectory(process, Combine(root, name));
            await process.BindAsync(
                Combine(root, "ram/" + name),
                Combine(root, name),
                MountFlags.Replace | MountFlags.Create);
        }

        await process.BindAsync(
            Combine(root, "host"),
            Combine(root, "n/host"),
            MountFlags.Replace | MountFlags.Create);
    }

    internal static bool IsDirectory(Stat stat) => (stat.Mode & 0x80000000U) != 0;

    internal static string Combine(string root, string path)
    {
        string name = path.Trim('/');
        if (name.Length == 0)
        {
            return root;
        }

        return root == "/" ? "/" + name : root + "/" + name;
    }

    private static async Task EnsureDirectory(Process process, string path)
    {
        try
        {
            Stat stat = await process.StatAsync(path);
            if (IsDirectory(stat))
            {
                return;
            }
        }
        catch (SyscallException)
        {
        }

        await process.CreateAsync(path, NinePConstants.OREAD, 0x800001FFU);
    }

    private static async Task WriteFile(Process process, string path, byte[] content)
    {
        int fd;
        try
        {
            fd = await process.OpenAsync(path, NinePConstants.OWRITE | NinePConstants.OTRUNC);
        }
        catch (SyscallException)
        {
            fd = await process.CreateAsync(path, NinePConstants.OWRITE, 0x1A4U);
        }

        try
        {
            await process.WriteAsync(fd, content);
        }

        // Stryker disable once Block : closing is cleanup; the process-local descriptor is not observable from the model
        finally
        {
            // Stryker disable once Statement : closing is cleanup; the process-local descriptor is not observable from the model
            await process.CloseAsync(fd);
        }
    }
}
