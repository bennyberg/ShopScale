using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace ShopScale.Testing;

/// <summary>
/// Records the measurements of one Meter (by name) while it's alive, so tests can check counters
/// and gauges (D62). Dispose it at the end of the test.
/// Pass the host's IMeterFactory as <paramref name="scope"/>: other test hosts in the same process create
/// meters with the same name, and their measurements would otherwise be counted too.
/// </summary>
public sealed class MetricCapture : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentQueue<(string Instrument, long Value, Dictionary<string, object?> Tags)> _measurements = new();

    public MetricCapture(string meterName, object? scope = null)
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == meterName && (scope is null || ReferenceEquals(instrument.Meter.Scope, scope)))
                listener.EnableMeasurementEvents(instrument);
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
            _measurements.Enqueue((instrument.Name, value, tags.ToArray().ToDictionary(t => t.Key, t => t.Value))));
        _listener.Start();
    }

    /// <summary>Sum of a counter's increments, optionally only those with a tag value.</summary>
    public long Sum(string instrument, string? tag = null, string? value = null) =>
        _measurements.Where(m => m.Instrument == instrument && (tag is null || Equals(m.Tags.GetValueOrDefault(tag), value)))
            .Sum(m => m.Value);

    /// <summary>Whether a measurement was recorded for the instrument with this tag value (0 counts).</summary>
    public bool Reported(string instrument, string? tag = null, string? value = null) =>
        _measurements.Any(m => m.Instrument == instrument && (tag is null || Equals(m.Tags.GetValueOrDefault(tag), value)));

    /// <summary>Asks every gauge for its current value, and returns it per value of the tag.</summary>
    public IReadOnlyDictionary<string, long> Observe(string instrument, string tag)
    {
        _measurements.Clear();
        _listener.RecordObservableInstruments();
        return _measurements.Where(m => m.Instrument == instrument)
            .ToDictionary(m => (string)m.Tags[tag]!, m => m.Value);
    }

    public void Dispose() => _listener.Dispose();
}
