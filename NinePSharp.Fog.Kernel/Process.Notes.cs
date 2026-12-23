using System.Text;
using Plan9.Utf;

namespace NinePSharp.Fog.Kernel;

// Notes, as proc.c's pushnote and popnote and sysproc.c's notify: at most NNOTE wait, posting one
// interrupts a call the process is blocked in, and each is delivered as a kernel call returns.
public sealed partial class Process
{
    internal const int NoteMax = 5;
    internal const int ErrMax = 128;
    private const int ArgsMax = 128;
    private readonly object debug = new();
    private readonly List<string> notes = [];
    private Func<string, bool>? notify;
    private bool notified;
    private CancellationTokenSource interrupt = new();
    private byte[] args = [];
    private string? setArgs;
    private CancellationTokenSource? alarm;
    private DateTimeOffset alarmDue;

    internal long NoteId { get; set; }

    internal bool Exited { get; private set; }

    // procargs: the text and what was written to args, or each argument quoted as %q quotes it.
    internal string Args
    {
        get
        {
            lock (debug)
            {
                if (setArgs is not null)
                {
                    return $"{Text} [{setArgs}]";
                }

                return string.Join(' ', Encoding.UTF8.GetString(args).Split('\0', StringSplitOptions.None)[..^1].Select(arg => Errors.Quote(arg, int.MaxValue)));
            }
        }

        set
        {
            lock (debug)
            {
                setArgs = value;
            }
        }
    }

    /// <summary>
    /// notify(2): each note is given to the handler, which returns true to continue, as noted(NCONT)
    /// does, or false to leave the note to its default, which ends the process with it as its status.
    /// The handler it replaces is returned, so one may be stacked on another as atnotify does.
    /// </summary>
    public Func<string, bool>? Notify(Func<string, bool>? handler)
    {
        lock (debug)
        {
            Func<string, bool>? previous = notify;
            notify = handler;
            return previous;
        }
    }

    /// <summary>
    /// alarm(2): an alarm note posted once the milliseconds have passed by the kernel's clock, or
    /// none for 0; the milliseconds the alarm set before had left are returned.
    /// </summary>
    public ValueTask<long> AlarmAsync(long milliseconds)
    {
        using Return returning = new(this, "Alarm");
        lock (debug)
        {
            DateTimeOffset now = kernel.Clock.GetUtcNow();
            long old = alarm is null ? 0 : Math.Max(0, (long)(alarmDue - now).TotalMilliseconds);
            alarm?.Cancel();
            alarm = null;
            if (milliseconds > 0)
            {
                var ringing = new CancellationTokenSource();
                (alarm, alarmDue) = (ringing, now + TimeSpan.FromMilliseconds(milliseconds));
                _ = RingAsync(milliseconds, ringing);
            }

            return ValueTask.FromResult(old);
        }
    }

    // pushnote: false when the process has exited or NNOTE notes already wait. The interrupt is
    // under the lock, as procinterrupt is under p->debug, so a note taken by Noted is never left
    // with its interrupt still to come.
    internal bool PostNote(string note)
    {
        lock (debug)
        {
            if (Exited || notes.Count >= NoteMax)
            {
                return false;
            }

            if (reaper is not null && (note == "kill" || reapsEveryNote))
            {
                _ = ReapAsync(note);
                return true;
            }

            notes.Add(note);
            interrupt.Cancel();
            return true;
        }
    }

    // devproc's read of note: the first note waiting, taken from the process.
    internal string? TakeNote()
    {
        lock (debug)
        {
            if (notes.Count == 0)
            {
                return null;
            }

            string note = notes[0];
            notes.RemoveAt(0);
            return note;
        }
    }

    // exec's copy of the arguments for proc(3): at most 128 bytes, and when that cuts the last
    // argument, a NUL at the last place fullrune finds a whole rune, as sysexec puts it.
    private void SaveArgs(IReadOnlyList<string> argv)
    {
        byte[] all = Encoding.UTF8.GetBytes(string.Concat(argv.Select(arg => arg + '\0')));
        all = all[..Math.Min(all.Length, ArgsMax)];
        if (all[^1] != 0)
        {
            int end = Enumerable.Range(1, ArgsMax - 1).Where(i => Utf.FullRune(all.AsSpan(i, ArgsMax - i))).Max();
            all[end] = 0;
            all = all[..(end + 1)];
        }

        lock (debug)
        {
            args = all;
            setArgs = null;
        }
    }

    // Each kernel call passes the process's interrupt with its own token, and fails "interrupted"
    // when a note cancels it.
    private Interruption Interruptible(CancellationToken cancellationToken)
    {
        lock (debug)
        {
            return new Interruption(cancellationToken, interrupt.Token);
        }
    }

    // popnote and notify, as a call returns: the first note waiting goes to the handler, unless one
    // is being handled; with no handler, it ends the process. The interrupt is made anew, so the
    // notes still waiting are delivered as later calls return.
    private void Noted()
    {
        string note;
        Func<string, bool>? handler;
        lock (debug)
        {
            if (notes.Count == 0 || notified)
            {
                return;
            }

            note = notes[0];
            notes.RemoveAt(0);
            if (interrupt.IsCancellationRequested)
            {
                interrupt = new CancellationTokenSource();
            }

            handler = notify;
            notified = handler is not null;
        }

        if (handler is null)
        {
            throw new ExitException(note);
        }

        bool carryOn;
        try
        {
            carryOn = handler(note);
        }
        finally
        {
            lock (debug)
            {
                notified = false;
            }
        }

        if (!carryOn)
        {
            throw new ExitException(note);
        }
    }

    // alarmkproc: the note posted, unless the alarm was cancelled or set anew first.
    private async Task RingAsync(long milliseconds, CancellationTokenSource ringing)
    {
        using (ringing)
        {
            // An alarm cancelled for another is no longer the process's, and one cancelled as the
            // process exits is refused by postnote, so a cancelled delay ends as one that ran out.
            await Task.Delay(TimeSpan.FromMilliseconds(milliseconds), kernel.Clock, ringing.Token).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            lock (debug)
            {
                if (alarm != ringing)
                {
                    return;
                }

                alarm = null;
            }
        }

        PostNote("alarm");
    }

    // procinterrupt without a note: every call the process is in fails "interrupted".
    private void Interrupt()
    {
        lock (debug)
        {
            interrupt.Cancel();
        }
    }

    private void Exit()
    {
        lock (debug)
        {
            alarm?.Cancel();
            Exited = true;
            notes.Clear();
        }

        kernel.Leave(this);
    }

    // A call's start and end, in a using declaration: a note waiting as the call begins is delivered
    // first, as 9front's clock would have given it, and one that came during the call as it returns.
    private readonly struct Return : IDisposable
    {
        private readonly Process process;
        private readonly string? state;

        // The call named as sysctab names it, the process's psstate while it runs, or null for one
        // that leaves the state as it is.
        public Return(Process process, string? name)
        {
            this.process = process;
            state = process.PsState;

            // Stryker disable once NullCoalescing : a call with no name is made only by a program between its calls, when there is no state, and no named call is made within another
            process.PsState = name ?? state;
            process.kernel.Traced?.Invoke(process, process.PsState);
            process.Noted();
        }

        public void Dispose()
        {
            process.PsState = state;
            process.Noted();
        }
    }

    // A token cancelled by either of two, without a linked source, whose disposal waits for a
    // cancellation already running: each registration is only unregistered, as Rendezvous does.
    private sealed class Interruption : IDisposable
    {
        private readonly CancellationTokenSource source = new();
        private readonly CancellationTokenRegistration caller;
        private readonly CancellationTokenRegistration note;

        public Interruption(CancellationToken caller, CancellationToken note)
        {
            this.caller = caller.Register(source.Cancel);
            this.note = note.Register(source.Cancel);
        }

        public CancellationToken Token => source.Token;

        // Unregistered rather than disposed, which would wait for a cancellation already running.
        // Stryker disable once all : unregistering only spares the tokens callbacks for a call that has ended
        public void Dispose()
        {
            caller.Unregister();
            note.Unregister();
        }
    }
}
