using DisVM;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Dis;

// One exec of a Dis module: a VM whose $Sys is the process, running init with exec's argv and a nil
// context until its last Prog ends; the end is the process's status as Inferno's sh reads it.
internal static class DisProgram
{
    /// <summary>Runs the module until its last Prog ends.</summary>
    public static Task RunAsync(Process process, DisModule module, IReadOnlyList<string> argv)
        => RunAsync(process, module, argv, CancellationToken.None);

    /// <summary>
    /// Runs the module until its last Prog ends or the token is cancelled; cancellation kills the
    /// VM, including a Prog parked in a kernel call.
    /// </summary>
    public static async Task RunAsync(
        Process process,
        DisModule module,
        IReadOnlyList<string> argv,
        CancellationToken cancellationToken)
    {
        // load reads through the process's namespace, never the silo host's disk.
        var vm = new DisVm(module.WordSize)
        {
            EndWithLastProg = true,
            ModuleSource = path => DisModuleSource.ReadAsync(process, path, DisLoader.ImageLimit),
        };
        vm.RegisterNativeModule(DisSys.Create(process));
        vm.RegisterNativeModule(MathNative.Create());
        vm.RegisterNativeModule(IPintsNative.Create());
        vm.RegisterNativeModule(CryptNative.Create());
        vm.RegisterNativeModule(KeyringNative.Create());

        if (cancellationToken.IsCancellationRequested)
        {
            process.Exits("kill");
        }

        using CancellationTokenRegistration registration = cancellationToken.Register(() => vm.Kill("kill"));
        string status;
        try
        {
            status = (await vm.RunAsync(module, long.MaxValue, [.. argv])).Status;
        }
        catch (DisRuntimeException error)
        {
            // A fault the VM does not raise as a Dis exception ends the process with its text.
            status = error.Message;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            status = "kill";
        }

        if (cancellationToken.IsCancellationRequested)
        {
            status = "kill";
        }

        process.Exits(status);
    }
}
