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
        // Each Prog is numbered in the kernel's id space, and its environment is the process's until
        // pctl gives it one of its own; load reads through the calling Prog's namespace, never the
        // silo host's disk, and the run's Progs are the prog device behind the process's #p.
        var progs = new DisProgs(process);
        var vm = new DisVm(module.WordSize)
        {
            EndWithLastProg = true,
            FirstProgHost = progs,
        };

        // A VM drops a kill that comes before its run has begun. One is kept here, and given again as
        // the run makes its first Prog, so none is lost between its being asked for and the run.
        string? ended = null;
        void End(string note)
        {
            Interlocked.CompareExchange(ref ended, note, null);
            vm.Kill(note);
        }

        vm.ProgIds = () =>
        {
            if (Volatile.Read(ref ended) is { } note)
            {
                vm.Kill(note);
            }

            return process.ReserveId();
        };
        progs.Vm = vm;

        // A ref FD the heap drops is closed in the group it was opened in, as freefd closes it.
        vm.FdUnreachable = fd =>
        {
            if (fd.Host is Process owner)
            {
                _ = CloseAsync(owner, fd.Fd);
            }
        };
        vm.ModuleSource = path => DisModuleSource.ReadAsync(vm.ProgHost is DisProg prog ? prog.Environment.Process : process, path, DisLoader.ImageLimit);
        vm.RegisterNativeModule(DisSys.Create(process, progs));
        vm.RegisterNativeModule(MathNative.Create());
        vm.RegisterNativeModule(IPintsNative.Create());
        vm.RegisterNativeModule(CryptNative.Create());
        vm.RegisterNativeModule(KeyringNative.Create());

        if (cancellationToken.IsCancellationRequested)
        {
            // Stryker disable once Statement : a run begun with the token cancelled is killed as it makes its first Prog, and ends with the same status
            process.Exits("kill");
        }

        process.AttachDevice("p", progs.Root, progs);

        // Stryker disable once String : the token is read again as the run ends, and gives the status whatever the VM was killed with
        using CancellationTokenRegistration registration = cancellationToken.Register(() => End("kill"));

        // A note posted to the process ends the run at once, every Prog with it, as a kill of a
        // WASM helper ends its OS process: Inferno has no notes, and the Progs make their calls in
        // environments of their own or loop making none, so a note would wait for a call of the
        // process's that may never come. The process then exits with the note, as an uncaught
        // exception of that text ends a Prog, and as Exits gives a reaped process's.
        process.SetReaper(
            note =>
            {
                End(note);
                return Task.CompletedTask;
            },
            everyNote: true);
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
            // Stryker disable once String : the token is read again below, and gives the status
            status = "kill";
        }

        if (cancellationToken.IsCancellationRequested)
        {
            status = "kill";
        }

        // The run's end ends every environment it made, as the Progs that held them are gone, once
        // the process's exit has let go its descriptors, as closefgrp does: a descriptor it held
        // open on a mount an environment serves, as export's, is clunked while the server still
        // answers; and what an environment waits for, such as a pipe's last writer, goes with them.
        _ = EndEnvironmentsAsync(process, progs);
        process.Exits(status);
    }

    private static async Task EndEnvironmentsAsync(Process process, DisProgs progs)
    {
        try
        {
            await process.Released;
            await progs.EndAsync();
        }
        finally
        {
            process.DetachDevice(progs.Root);
        }
    }

    // A close whose group may already have ended with its environment.
    private static async Task CloseAsync(Process owner, int fd)
    {
        try
        {
            await owner.CloseAsync(fd);
        }

        // Stryker disable once Equality, Logical : nothing awaits this close, so a failure it let through would be seen by no one
        catch (Exception error) when (error is SyscallException or ObjectDisposedException or InvalidOperationException)
        {
            // Nothing is left to close.
        }
    }
}
