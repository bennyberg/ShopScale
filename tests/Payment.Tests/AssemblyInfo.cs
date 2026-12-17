// Two test classes start their own Payment.Api on MassTransit's in-memory transport, which is
// shared within the test process; run them one after another (same reason as Order.Tests).
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
