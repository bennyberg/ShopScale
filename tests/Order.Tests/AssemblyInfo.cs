// Each test class starts its own Order.Api on MassTransit's in-memory transport, and those
// transports are shared within the test process: in parallel, one app would consume another
// app's saga messages. So the classes run one after another. (A few messages still queued when
// one class's app stops can reach the next app, where they fault harmlessly: "order not found".)
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]
