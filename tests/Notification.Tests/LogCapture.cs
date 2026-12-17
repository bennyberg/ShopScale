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
}
