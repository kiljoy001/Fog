using Xunit;

// The helper registry is process-global and a scenario's teardown reaps every helper; serial
// execution keeps one scenario's teardown from ending another scenario's helper.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
