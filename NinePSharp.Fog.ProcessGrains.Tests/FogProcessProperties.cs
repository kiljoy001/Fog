using FsCheck.Xunit;
using Xunit;

namespace NinePSharp.Fog.ProcessGrains.Tests;

/// <summary>PG-001, PG-002 and PG-005 as properties over generated inputs.</summary>
public sealed class FogProcessProperties
{
    [Property(MaxTest = 100)]
    public bool ReservedPidsAreUnique(int count)
    {
        int n = (count & 0x7fffffff) % 128;
        var allocator = new PidAllocator();
        var pids = new HashSet<long>();
        for (int i = 0; i < n; i++)
        {
            pids.Add(allocator.Reserve());
        }

        return pids.Count == n;
    }

    [Property(MaxTest = 100)]
    public bool PhasesOnlyMoveForward(byte[] steps)
    {
        var process = new FogProcess(new FogProcessState { Pid = 1, Phase = ProcessPhase.Spawned });
        ProcessPhase current = process.Phase;
        foreach (byte step in steps)
        {
            ProcessPhase next = (ProcessPhase)(step % 5);
            bool moved = process.TryTransition(next);
            ProcessPhase after = process.Phase;
            if (!moved && after != current)
            {
                return false;
            }

            if (Terminal(current) && after != current)
            {
                return false;
            }

            current = after;
        }

        return true;
    }

    [Property(MaxTest = 100)]
    public bool TerminalStatusIsWrittenOnce(string first, string second)
    {
        var process = new FogProcess(new FogProcessState { Pid = 1, Phase = ProcessPhase.Running });

        process.Exit(first);
        process.Exit(second);

        return process.TerminalStatus == first && process.Phase == ProcessPhase.Exited;
    }

    private static bool Terminal(ProcessPhase phase)
        => phase is ProcessPhase.Exited or ProcessPhase.Killed or ProcessPhase.Failed;
}
