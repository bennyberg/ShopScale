// Two test classes start their own Cart.Api; run them one after another (the in-memory MassTransit
// transport is shared within the test process, see Order.Tests).
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
