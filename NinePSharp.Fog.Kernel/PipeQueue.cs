namespace NinePSharp.Fog.Kernel;

// One direction of a pipe: qio's queue without Qmsg or Qcoalesce.
internal sealed class PipeQueue
{
    public const string Hungup = "i/o on hungup channel";
    public const int MaxLimit = 256 * 1024;
    private const int Atomic = 64 * 1024;
    private readonly object gate = new();
    private readonly LinkedList<byte[]> blocks = new();
    private readonly LinkedList<TaskCompletionSource> readers = new();
    private TaskCompletionSource changed = NewSignal();
    private long read;
    private long written;
    private bool closed;
    private int eof;
    private int limit = MaxLimit;

    // qlen: what is queued for the reader.
    public long Length
    {
        get
        {
            lock (gate)
            {
                return written - read;
            }
        }
    }

    // Whether the other end has gone, so a read past what is queued is end of file.
    public bool HungUp
    {
        get
        {
            lock (gate)
            {
                return closed;
            }
        }
    }

    // qread: the readers take their turns on the queue's rlock, a qlock, in the order they came, so
    // the one that has waited longest is given what comes next. A reader interrupted while it waits
    // leaves the line, passing its turn on if it had it.
    public async Task<ReadOnlyMemory<byte>> ReadAsync(int count, CancellationToken cancellationToken)
    {
        var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        LinkedListNode<TaskCompletionSource> place;
        lock (gate)
        {
            place = readers.AddLast(turn);
            if (readers.First == place)
            {
                turn.SetResult();
            }
        }

        try
        {
            await Waiting.UntilAsync(turn.Task, cancellationToken);
            for (; ;)
            {
                Task wait;
                lock (gate)
                {
                    if (blocks.First is { Value: byte[] block })
                    {
                        blocks.RemoveFirst();
                        if (block.Length > count)
                        {
                            blocks.AddFirst(block[count..]);
                            block = block[..count];
                        }

                        read += block.Length;
                        Signal();
                        return block;
                    }

                    if (closed)
                    {
                        return eof++ < 3 ? ReadOnlyMemory<byte>.Empty : throw new IOException(Hungup);
                    }

                    wait = changed.Task;
                }

                await Waiting.UntilAsync(wait, cancellationToken);
            }
        }
        finally
        {
            lock (gate)
            {
                bool first = readers.First == place;
                readers.Remove(place);
                if (first)
                {
                    readers.First?.Value.SetResult();
                }
            }
        }
    }

    public async Task<int> WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        int sofar = 0;
        do
        {
            int n = Math.Min(data.Length - sofar, Atomic);
            long end;
            lock (gate)
            {
                if (closed)
                {
                    throw new PipeClosedException();
                }

                blocks.AddLast(data.Slice(sofar, n).ToArray());
                written += n;
                end = written;
                Signal();
            }

            sofar += n;
            await FlowAsync(end, cancellationToken);
        }
        while (sofar < data.Length);
        return data.Length;
    }

    public void Hangup()
    {
        lock (gate)
        {
            closed = true;
            Signal();
        }
    }

    // qsetlimit: writers wait once more than the limit is queued; waiting writers look again.
    public void SetLimit(int bytes)
    {
        lock (gate)
        {
            limit = bytes;
            Signal();
        }
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // qflow: the writer waits until no more than the limit is queued ahead of the end of its write.
    private async Task FlowAsync(long end, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task wait;
            lock (gate)
            {
                if (end - read <= limit || closed)
                {
                    return;
                }

                wait = changed.Task;
            }

            await Waiting.UntilAsync(wait, cancellationToken);
        }
    }

    private void Signal()
    {
        TaskCompletionSource previous = changed;
        changed = NewSignal();
        previous.SetResult();
    }
}
