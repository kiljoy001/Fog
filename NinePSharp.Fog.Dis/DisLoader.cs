using DisVM;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Dis;

// exec's loader for Dis (fog-v1-profiles/Dis.md, "A program is a process"): a module, plain or
// signed, is known by its magic word, read whole, read at the word size its image gives and parsed
// as that Dis before anything of the process changes, and refused as an invalid executable when it
// cannot be parsed or has no init of Command's type. The program it returns runs init as one Fog
// process.
public sealed class DisLoader
{
    // The largest image exec reads.
    public const int ImageLimit = 64 << 20;

    // init: fn(ctxt: ref Draw->Context, argv: list of string), as limbo signs Command's init.
    internal const int CommandInit = 0x4244b354;

    /// <summary>Loads a Dis image for exec, leaving an invalid image as exec's error.</summary>
    public ValueTask<ProgramMain?> LoadAsync(Process process, string path, ReadOnlyMemory<byte> header)
        => LoadAsync(process, path, header, CancellationToken.None);

    /// <summary>
    /// Loads a Dis image whose program ends when the token is cancelled, killing the VM and every
    /// Prog in it.
    /// </summary>
    public async ValueTask<ProgramMain?> LoadAsync(
        Process process,
        string path,
        ReadOnlyMemory<byte> header,
        CancellationToken cancellationToken)
    {
        if (!IsDis(header.Span))
        {
            return null;
        }

        DisModule module = Parse(await process.ReadImageAsync(path, ImageLimit), path);
        return (running, argv) => DisProgram.RunAsync(running, module, argv, cancellationToken);
    }

    // The word size exec reads an image as: DisModule.DetectWordSize reads it from the image. This
    // is the one place the choice is made; the VM takes its word size from the module parsed here.
    internal static WordSize ImageWordSize(byte[] image) => DisModule.DetectWordSize(image);

    // The image as a Dis command of its own word size, or exec's "exec header invalid" whatever is
    // wrong with it.
    internal static DisModule Parse(byte[] image, string path)
    {
        DisModule module;
        try
        {
            module = DisModule.Load(image, ImageWordSize(image), path);
        }
        catch (DisFormatException)
        {
            throw new SyscallException(Errors.BadExec);
        }

        // The VM starts a run at the entry pc, so init must be the entry for the run to be init's.
        if (!module.ExternalLinks.Any(link => link is { Name: "init", Signature: CommandInit } && link.Pc == module.EntryPc))
        {
            throw new SyscallException(Errors.BadExec);
        }

        return module;
    }

    // XMAGIC (819248) and SMAGIC (923426) as Dis operands, isa.h.
    internal static bool IsDis(ReadOnlySpan<byte> header)
        => header.StartsWith((ReadOnlySpan<byte>)[0xc0, 0x0c, 0x80, 0x30]) || header.StartsWith((ReadOnlySpan<byte>)[0xc0, 0x0e, 0x17, 0x22]);
}
