namespace ShopScale.Contracts;

/// <summary>
/// Marks a message that belongs to one order (DESIGN.md §11, D60). While such a message is
/// handled, ServiceDefaults adds its OrderId to every log line and to the trace span, so a
/// checkout's logs and traces can be found by OrderId in Grafana.
/// Only a marker: it never travels as a message type of its own (excluded from the topology).
/// </summary>
public interface IOrderMessage
{
    Guid OrderId { get; }
}
