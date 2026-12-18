using System.Collections.Concurrent;
using Serilog.Core;
using Serilog.Events;

namespace ShopScale.Notification.Tests;

/// <summary>
/// A Serilog sink that keeps every log event in memory. The factory registers it as a service, and
/// ServiceDefaults' ReadFrom.Services adds it to the app's real Serilog pipeline.
/// </summary>
public class LogCapture : ILogEventSink
{
    public static readonly ConcurrentQueue<LogEvent> Events = new();

    public void Emit(LogEvent logEvent) => Events.Enqueue(logEvent);

    public static IReadOnlyList<LogEvent> WithProperty(string name, string value) =>
        [.. Events.Where(e => e.Properties.TryGetValue(name, out var v) && v.ToString().Trim('"') == value)];

    /// <summary>
    /// Waits until a line with the property matches, and returns the lines with the property. Some lines
    /// are written just after the harness reports the message consumed (the filter's "Handled" line).
    /// </summary>
    public static async Task<IReadOnlyList<LogEvent>> WaitForAsync(string name, string value, Func<LogEvent, bool> match, int seconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (true)
        {
            var events = WithProperty(name, value);
            if (events.Any(match) || DateTime.UtcNow > deadline) return events;
            await Task.Delay(50);
        }
    }
}
