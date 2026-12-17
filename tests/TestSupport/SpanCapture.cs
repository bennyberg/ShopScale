using System.Collections.Concurrent;
using System.Diagnostics;

namespace ShopScale.Testing;

/// <summary>
/// Records finished spans (Activities) from the given sources while it's alive, so tests can check
/// their tags and links (D60, D61). Dispose it at the end of the test.
/// </summary>
public sealed class SpanCapture : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly ConcurrentQueue<Activity> _spans = new();

    public SpanCapture(params string[] sourceNames)
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => sourceNames.Contains(source.Name),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = _spans.Enqueue,
        };
        ActivitySource.AddActivityListener(_listener);
    }

    /// <summary>Waits until a finished span has this tag value (and matches), and returns it.</summary>
    public async Task<Activity> WithTagAsync(string tag, string value, Func<Activity, bool>? match = null, int seconds = 15)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var span = _spans.FirstOrDefault(s => s.GetTagItem(tag) as string == value && (match is null || match(s)));
            if (span is not null)
                return span;
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"No span with {tag} = {value} within {seconds} s.");
            await Task.Delay(25);
        }
    }

    public void Dispose() => _listener.Dispose();
}
