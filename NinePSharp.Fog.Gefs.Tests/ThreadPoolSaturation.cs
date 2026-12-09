using Xunit;

namespace NinePSharp.Fog.Gefs.Tests;

// Two workers: one, if the test itself runs on the pool, is the test's, and the other is blocked,
// so no queued task can run until the test lets it go. The pool's limits are restored in Dispose.
internal sealed class ThreadPoolSaturation : IDisposable
{
    private readonly int minWorker;
    private readonly int minCompletion;
    private readonly int maxWorker;
    private readonly int maxCompletion;
    private readonly ManualResetEventSlim release = new();
    private readonly CountdownEvent finished = new(2);

    private ThreadPoolSaturation(int minWorker, int minCompletion, int maxWorker, int maxCompletion)
    {
        this.minWorker = minWorker;
        this.minCompletion = minCompletion;
        this.maxWorker = maxWorker;
        this.maxCompletion = maxCompletion;
    }

    public static ThreadPoolSaturation Enter()
    {
        ThreadPool.GetMinThreads(out int minWorker, out int minCompletion);
        ThreadPool.GetMaxThreads(out int maxWorker, out int maxCompletion);
        if (!ThreadPool.SetMinThreads(2, 2))
        {
            Assert.Fail("the pool's minimum could not be set");
        }

        if (!ThreadPool.SetMaxThreads(2, 2))
        {
            ThreadPool.SetMinThreads(minWorker, minCompletion);
            Assert.Fail("the pool's maximum could not be set");
        }

        var saturation = new ThreadPoolSaturation(minWorker, minCompletion, maxWorker, maxCompletion);
        for (int i = 0; i < 2; i++)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                saturation.release.Wait();
                saturation.finished.Signal();
            });
        }

        if (!SpinWait.SpinUntil(
                () =>
                {
                    ThreadPool.GetAvailableThreads(out int worker, out _);
                    return worker == 0;
                },
                TimeSpan.FromSeconds(10)))
        {
            saturation.Abort();
            Assert.Fail("the pool still had a free worker");
        }

        return saturation;
    }

    public void Dispose()
    {
        release.Set();
        Restore();
        finished.Wait(TimeSpan.FromSeconds(30));
        release.Dispose();
        finished.Dispose();
    }

    private void Abort()
    {
        release.Set();
        Restore();
    }

    private void Restore()
    {
        ThreadPool.SetMaxThreads(maxWorker, maxCompletion);
        ThreadPool.SetMinThreads(minWorker, minCompletion);
    }
}
