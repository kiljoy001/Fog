using Xunit;

// The helper registry is process-global and a scenario's teardown reaps every helper; serial
// execution keeps one scenario's teardown from ending another scenario's helper. Removing this
// makes "A second helper waits for the only admitted slot and runs after the first is reaped"
// fail when it runs beside another helper scenario.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
