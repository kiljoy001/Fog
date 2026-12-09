using DisVM;
using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Dis;

// One exec of a Dis module: a VM whose $Sys is the process, running init with exec's argv and a nil
// context until its last Prog ends; the end is the process's status as Inferno's sh reads it.
internal static class DisProgram
{
    public static async Task RunAsync(Process process, DisModule module, IReadOnlyList<string> argv)
    {
        var vm = new DisVm(module.WordSize) { EndWithLastProg = true };
        vm.RegisterNativeModule(DisSys.Create(process));
        vm.RegisterNativeModule(MathNative.Create());
        vm.RegisterNativeModule(IPintsNative.Create());
        vm.RegisterNativeModule(CryptNative.Create());
        vm.RegisterNativeModule(KeyringNative.Create());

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

        process.Exits(status);
    }
}
