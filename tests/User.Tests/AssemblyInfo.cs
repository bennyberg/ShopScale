// Each test class starts its own User.Api on MassTransit's in-memory transport, which is shared
// within the test process; run them one after another (same reason as Order.Tests).
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
