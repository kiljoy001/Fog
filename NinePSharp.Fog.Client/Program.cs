using System.Runtime.InteropServices;
using NinePSharp.Fog.Client;

// fog on the console it is run from: System.Console and the machine as ConsoleLocal takes them.
// fog scratch serves until interrupted or terminated.
Local local = ConsoleLocal.Create(new SystemConsole());
if (args is ["scratch", .. var rest])
{
    using var stop = new CancellationTokenSource();
    using PosixSignalRegistration term = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal =>
    {
        signal.Cancel = true;
        stop.Cancel();
    });
    using PosixSignalRegistration interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal =>
    {
        signal.Cancel = true;
        stop.Cancel();
    });
    return await ScratchService.RunAsync(rest, local, stop.Token);
}

return await Rcpu.RunAsync(args, local, CancellationToken.None);
