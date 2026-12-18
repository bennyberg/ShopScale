using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using ShopScale.OrderService.Data;

namespace ShopScale.OrderService.Checkout.Saga;

/// <summary>
/// Business metrics of the checkout saga (DESIGN.md §11, D62), exported over OTLP like all others.
///  - Counters (go up by one per saga step): checkouts started, confirmed, cancelled by reason,
///    refunds. Grafana turns them into rates ("cancelled per minute, by reason"). A step whose
///    transaction fails and is retried can count twice; the gauge below is always exact.
///  - Gauge (a current value): how many sagas are in each state, read from the database by
///    <see cref="CheckoutStateSampler"/>. "AwaitingPayment" = checkouts waiting for payment now.
/// In Prometheus: shopscale_checkout_started_total, ..._cancelled_total{reason=...}, shopscale_checkout_sagas{state=...}.
/// </summary>
public sealed class CheckoutMetrics
{
    public const string MeterName = "ShopScale.Order";

    /// <summary>The saga states the gauge always reports, 0 included (a missing series looks like "no data").</summary>
    public static readonly string[] States = ["ReservingStock", "AwaitingPayment", "Confirmed", "Cancelled"];

    private readonly Counter<long> _started;
    private readonly Counter<long> _confirmed;
    private readonly Counter<long> _cancelled;
    private readonly Counter<long> _refunds;
    private volatile IReadOnlyDictionary<string, long> _sagasByState = new Dictionary<string, long>();

    // IMeterFactory (from DI) owns the Meter: one per app, disposed with it, and tests can listen to it.
    public CheckoutMetrics(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        _started = meter.CreateCounter<long>("shopscale.checkout.started", "{checkout}", "Checkouts whose saga started");
        _confirmed = meter.CreateCounter<long>("shopscale.checkout.confirmed", "{checkout}", "Checkouts paid and confirmed");
        _cancelled = meter.CreateCounter<long>("shopscale.checkout.cancelled", "{checkout}", "Checkouts cancelled, by reason");
        _refunds = meter.CreateCounter<long>("shopscale.checkout.refunds", "{payment}", "Payments refunded because they arrived after a cancel");
        meter.CreateObservableGauge("shopscale.checkout.sagas", ObserveSagas, "{saga}", "Checkout sagas per state");
    }

    /// <summary>
    /// Reports every counter series at 0. Prometheus computes "how much did it grow" from the
    /// difference between samples, so a series whose first sample is already 1 loses that 1.
    /// Called by the sampler once the app runs: OpenTelemetry only listens from then on, and a
    /// measurement made earlier (e.g. in this constructor) is lost.
    /// </summary>
    public void ReportZeros()
    {
        _started.Add(0);
        _confirmed.Add(0);
        _refunds.Add(0);
        foreach (var reason in ReasonCategories)
            _cancelled.Add(0, new KeyValuePair<string, object?>("reason", reason));
    }

    public static readonly string[] ReasonCategories = ["out_of_stock", "payment_timeout", "payment_failed", "customer"];

    public void Started() => _started.Add(1);
    public void Confirmed() => _confirmed.Add(1);
    public void Cancelled(string reason) => _cancelled.Add(1, new KeyValuePair<string, object?>("reason", ReasonCategory(reason)));
    public void Refunded() => _refunds.Add(1);

    /// <summary>Called by the sampler with fresh counts from the database.</summary>
    public void SetSagasByState(IReadOnlyDictionary<string, long> counts) => _sagasByState = counts;

    /// <summary>A few fixed values, so the label doesn't get one series per free-text reason.</summary>
    public static string ReasonCategory(string reason) =>
        reason == CheckoutStateMachine.OutOfStockReason ? "out_of_stock"
        : reason == CheckoutStateMachine.PaymentTimeoutReason ? "payment_timeout"
        : reason.StartsWith(CheckoutStateMachine.PaymentFailedReasonPrefix, StringComparison.Ordinal) ? "payment_failed"
        : "customer";

    private IEnumerable<Measurement<long>> ObserveSagas()
    {
        var counts = _sagasByState;
        foreach (var state in States)
            yield return new Measurement<long>(counts.GetValueOrDefault(state), new KeyValuePair<string, object?>("state", state));
    }
}

/// <summary>
/// Counts sagas per state every 15 s for the gauge. A gauge's callback must be quick and can't be
/// async, so the database query runs here and the callback only reads the latest result.
/// </summary>
public sealed class CheckoutStateSampler(IServiceScopeFactory scopes, CheckoutMetrics metrics, ILogger<CheckoutStateSampler> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        metrics.ReportZeros();
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await RefreshAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // e.g. the database is restarting: keep the last numbers, try again next time.
                logger.LogWarning(ex, "Could not count checkout sagas");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>One sample: SELECT "CurrentState", count(*) FROM "CheckoutSaga" GROUP BY "CurrentState".</summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrderDbContext>();
        var counts = await db.Set<CheckoutState>()
            .GroupBy(s => s.CurrentState)
            .Select(g => new { State = g.Key, Count = g.LongCount() })
            .ToDictionaryAsync(x => x.State, x => x.Count, ct);
        metrics.SetSagasByState(counts);
    }
}
