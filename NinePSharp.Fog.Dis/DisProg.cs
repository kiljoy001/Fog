using DisVM;

namespace NinePSharp.Fog.Dis;

// One Prog: its id, its Prog group, its environment, the queue its end is told to, and the queue
// the ends of the Progs it spawns are told to, as Osenv's waitq and childq.
internal sealed class DisProg(DisProgs run, int id, int group, DisEnvironment environment, DisWait? waitQueue) : IDisProgHost
{
    private readonly CancellationTokenSource ending = new();

    public int Id => id;

    public int Group { get; set; } = group;

    public DisEnvironment Environment { get; set; } = environment;

    public DisWait? WaitQueue { get; set; } = waitQueue;

    public DisWait? ChildQueue { get; set; }

    // Cancelled at the Prog's end, killed or not: a call it left running, as stream's loop that
    // looks at p->kill, stops.
    public CancellationToken Ending => ending.Token;

    // newprog: the new Prog's group and environment are its spawner's, and its waitq is the
    // spawner's childq.
    public object Share(int child)
    {
        DisWait? queue;
        lock (run.Gate)
        {
            queue = ChildQueue;
        }

        var spawned = new DisProg(run, child, Group, Environment.Share(), queue);
        run.Add(spawned);
        return spawned;
    }

    public void Ended(string module, string status)
    {
        ending.Cancel();
        run.Remove(this, module, status);
        Environment.Release();
    }
}
