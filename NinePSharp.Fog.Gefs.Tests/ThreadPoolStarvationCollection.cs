using Xunit;

namespace NinePSharp.Fog.Gefs.Tests;

// The queue and writer must not depend on a free thread-pool worker: both run their work on a
// task of their own while a caller waits, and gefs gives its sync process a proc of its own.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ThreadPoolStarvationCollection
{
    public const string Name = "thread pool starvation";
}
