using NinePSharp.Constants;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Dis;

// load's module source (fog-v1-profiles/Dis.md, "Modules come from the namespace"): a module is
// opened for reading through the process, as readmod's kopen(path, OREAD), read whole up to exec's
// image limit and closed. The VM asks for every load of a path that is not a built-in, so the
// silo host's disk is never read and a namespace change is seen by the next load.
internal static class DisModuleSource
{
    // readmod's text for a module it will not read.
    public const string TooLong = "implausible length";

    private const int Block = 8192;

    /// <summary>The bytes of the module at <paramref name="path"/> in the process's namespace.</summary>
    /// <exception cref="SyscallException">The kernel's error in Inferno's order, or <see cref="TooLong"/>.</exception>
    public static async Task<byte[]> ReadAsync(Process process, string path, int limit)
    {
        int fd;
        try
        {
            fd = await process.OpenAsync(path, NinePConstants.OREAD);
        }
        catch (SyscallException error)
        {
            throw new SyscallException(DisSys.InfernoOrder(error.Message));
        }

        try
        {
            var image = new MemoryStream();
            for (ReadOnlyMemory<byte> block; !(block = await process.ReadAsync(fd, Block)).IsEmpty;)
            {
                if (image.Length + block.Length > limit)
                {
                    throw new SyscallException(TooLong);
                }

                image.Write(block.Span);
            }

            return image.ToArray();
        }
        finally
        {
            await process.CloseAsync(fd);
        }
    }
}
