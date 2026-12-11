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
        "ready",
    ];

    public static async Task SetupAsync(Process process, string root)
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
                _ => [],
            };
            await WriteFile(process, Combine(root, file), content);
        }

        byte[] proof = Encoding.UTF8.GetBytes(Proof);
        await WriteFile(process, Combine(root, "host/proof"), proof);
        await WriteFile(process, Combine(root, "proof"), proof);
        await process.BindAsync(
            Combine(root, "host"),
            Combine(root, "n/host"),
            MountFlags.Replace | MountFlags.Create);
    }

    private static async Task EnsureDirectory(Process process, string path)
    {
        try
        {
            Stat stat = await process.StatAsync(path);
            if ((stat.Mode & 0x80000000U) != 0)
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
        finally
        {
            await process.CloseAsync(fd);
        }
    }

    private static string Combine(string root, string path)
    {
        string name = path.Trim('/');
        if (name.Length == 0)
        {
            return root;
        }

        return root == "/" ? "/" + name : root + "/" + name;
    }
}
