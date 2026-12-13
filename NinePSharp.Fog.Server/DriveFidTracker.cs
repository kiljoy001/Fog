using System.Buffers.Binary;
using System.Text;
using NinePSharp.Constants;

namespace NinePSharp.Fog.Server;

/// <summary>
/// Tracks the Fog-side path of each 9P fid so the user drive is persisted once
/// when a fid under ram/n/local is created, removed, wstat'ed or clunked.
/// </summary>
public sealed class DriveFidTracker
{
    public const string Drive = LocalDrive.RelativePath;

    private readonly Dictionary<uint, string> paths = [];

    public void Reset() => paths.Clear();

    public bool Track(byte[] request)
    {
        if (request.Length < 7)
        {
            return false;
        }

        byte type = request[4];
        if (type == (byte)MessageTypes.Tversion)
        {
            paths.Clear();
            return false;
        }

        if (type == (byte)MessageTypes.Tattach)
        {
            paths[BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(7, 4))] = string.Empty;
            return false;
        }

        if (type == (byte)MessageTypes.Twalk)
        {
            uint fid = BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(7, 4));
            uint newfid = BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(11, 4));
            ushort count = BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(15, 2));
            string path = paths.GetValueOrDefault(fid, string.Empty);
            int offset = 17;
            for (int index = 0; index < count; index++)
            {
                string name = ReadString(request, ref offset);
                path = Walk(path, name);
            }

            paths[newfid] = path;
            return false;
        }

        if (type == (byte)MessageTypes.Tcreate)
        {
            uint fid = BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(7, 4));
            int offset = 11;
            string name = ReadString(request, ref offset);
            string parent = paths.GetValueOrDefault(fid, string.Empty);
            paths[fid] = Combine(parent, name);
            return IsDrive(parent) || IsDrive(paths[fid]);
        }

        if (type is (byte)MessageTypes.Tclunk or (byte)MessageTypes.Tremove or (byte)MessageTypes.Twstat)
        {
            uint fid = BinaryPrimitives.ReadUInt32LittleEndian(request.AsSpan(7, 4));

            // Stryker disable once String : an unknown fid is the root; only drive paths persist
            string path = paths.GetValueOrDefault(fid, string.Empty);
            bool persist = IsDrive(path);
            if (type is (byte)MessageTypes.Tclunk or (byte)MessageTypes.Tremove)
            {
                paths.Remove(fid);
            }

            return persist;
        }

        return false;
    }

    public bool Knows(uint fid) => paths.ContainsKey(fid);

    public string PathOf(uint fid) => paths.GetValueOrDefault(fid, string.Empty);

    private static bool IsDrive(string path)
        => path == Drive || path.StartsWith(Drive + "/", StringComparison.Ordinal);

    private static string Walk(string path, string name)
    {
        if (name is "." or "")
        {
            return path;
        }

        if (name == "..")
        {
            int slash = path.LastIndexOf('/');

            // Stryker disable once Equality : tracked paths are relative, so a leading slash cannot occur
            return slash < 0 ? string.Empty : path[..slash];
        }

        return Combine(path, name);
    }

    private static string Combine(string parent, string name)
        => parent.Length == 0 ? name : parent + "/" + name;

    private static string ReadString(byte[] request, ref int offset)
    {
        int length = BinaryPrimitives.ReadUInt16LittleEndian(request.AsSpan(offset, 2));
        offset += 2;
        string value = Encoding.UTF8.GetString(request, offset, length);
        offset += length;
        return value;
    }
}
