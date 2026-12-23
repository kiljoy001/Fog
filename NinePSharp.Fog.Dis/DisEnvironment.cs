using NinePSharp.Fog.Kernel;

namespace NinePSharp.Fog.Dis;

// A Prog's environment, Inferno's Osenv (fog-v1-profiles/Dis.md, "Progs are threads of the
// process"): kernel groups the Progs holding it share, counted as newprog and closepgrp count a
// group's references. One pctl made is ended by the last Prog to let it go, closing what it alone
// held; the process's own is the process's, and only its end ends it.
internal sealed class DisEnvironment(Process process, bool made)
{
    private int holders = 1;

    public Process Process => process;

    public DisEnvironment Share()
    {
        Interlocked.Increment(ref holders);
        return this;
    }

    public void Release()
    {
        if (Interlocked.Decrement(ref holders) == 0)
        {
            _ = EndAsync();
        }
    }

    // The end of a run ends every environment it made, whoever still held one.
    public Task EndAsync() => made ? process.EndEnvironmentAsync().AsTask() : Task.CompletedTask;
}
