using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Formatting.Compact;
using Serilog.Sinks.OpenTelemetry;

// The namespace is Microsoft.Extensions.Hosting on purpose (Aspire convention): every service's
// Program.cs already imports it, so AddServiceDefaults() is available without an extra using.
namespace Microsoft.Extensions.Hosting;

/// <summary>
/// Cross-cutting setup shared by every ShopScale service (DESIGN.md §11):
/// OpenTelemetry traces and metrics, Serilog logging, health endpoints,
/// and resilient HttpClient defaults.
/// Each service calls builder.AddServiceDefaults() and app.UseServiceDefaults().
/// </summary>
public static class Extensions
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    /// <summary>Health checks with this tag must pass for the process to count as alive.</summary>
    public const string LiveTag = "live";

    /// <summary>Where Docker (and later Kubernetes) mounts secret files.</summary>
    public const string SecretsDirectory = "/run/secrets";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        // Each file in /run/secrets becomes one configuration value (D41): a file named
        // "ConnectionStrings__UserDb" sets ConnectionStrings:UserDb. Added last, so secrets
        // override appsettings and environment variables. Missing folder = nothing happens.
        builder.Configuration.AddKeyPerFile(SecretsDirectory, optional: true);

        builder.AddSerilogLogging();
        builder.ConfigureOpenTelemetry();
        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            // Every HttpClient gets retries, timeouts and a circuit breaker...
            http.AddStandardResilienceHandler();
            // ...and can use logical names like http://user instead of host:port.
            http.AddServiceDiscovery();
        });

        return builder;
    }

    /// <summary>
    /// Serilog is the only logging pipeline (DESIGN.md D20). It writes to the console
    /// (JSON outside Development, for docker logs and Loki) and sends the same events over OTLP
    /// when an OpenTelemetry endpoint is configured (the Aspire dashboard, later Grafana).
    /// Serilog adds the current TraceId/SpanId to every event, so logs and traces can be linked.
    /// </summary>
    public static TBuilder AddSerilogLogging<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var config = builder.Configuration;
        var serviceName = config["OTEL_SERVICE_NAME"] ?? builder.Environment.ApplicationName;
        var isDevelopment = builder.Environment.IsDevelopment();

        builder.Services.AddSerilog((services, logger) =>
        {
            logger
                .ReadFrom.Configuration(config) // "Serilog" section in appsettings.json: minimum levels
                .ReadFrom.Services(services)    // extra sinks registered as ILogEventSink (tests use this)
                // AddAuthentication() registers ASP.NET Data Protection, which warns at startup that its
                // keys aren't persisted. No ShopScale service uses it (no cookies, no protected payloads),
                // so only real errors from it are logged.
                .MinimumLevel.Override("Microsoft.AspNetCore.DataProtection", Serilog.Events.LogEventLevel.Error)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("service", serviceName);

            if (isDevelopment)
                logger.WriteTo.Console(outputTemplate:
                    "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}");
            else
                logger.WriteTo.Console(new RenderedCompactJsonFormatter());

            var otlpEndpoint = config["OTEL_EXPORTER_OTLP_ENDPOINT"];
            if (!string.IsNullOrWhiteSpace(otlpEndpoint))
            {
                logger.WriteTo.OpenTelemetry(otlp =>
                {
                    otlp.Endpoint = otlpEndpoint;
                    otlp.Protocol = config["OTEL_EXPORTER_OTLP_PROTOCOL"] == "http/protobuf"
                        ? OtlpProtocol.HttpProtobuf
                        : OtlpProtocol.Grpc;
                    otlp.Headers = ParseOtlpHeaders(config["OTEL_EXPORTER_OTLP_HEADERS"]);
                    otlp.ResourceAttributes = new Dictionary<string, object> { ["service.name"] = serviceName };
                });
            }
        });

        return builder;
    }

    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()   // request rate, latency, errors
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation();          // GC, thread pool, memory
            })
            .WithTracing(tracing =>
            {
                tracing.AddSource(builder.Environment.ApplicationName)
                    .AddAspNetCoreInstrumentation(aspnet =>
                        // Kubernetes probes hit /health/* every few seconds; don't trace them.
                        aspnet.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                    .AddHttpClientInstrumentation();
            });

        // Export traces and metrics only when an endpoint is configured (Aspire sets it automatically).
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            builder.Services.AddOpenTelemetry().UseOtlpExporter();

        return builder;
    }

    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        // "self" just proves the process answers. Services add their own checks (database, Redis...).
        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), [LiveTag]);

        return builder;
    }

    /// <summary>
    /// Adds request logging and maps the health endpoints (DESIGN.md §5):
    ///  - /health/live:  only "live" checks; if it fails, Kubernetes restarts the container.
    ///  - /health/ready: every check (database, ...); if it fails, the instance gets no traffic.
    /// They return only "Healthy" / "Unhealthy", so they reveal nothing about the system.
    /// Call this early in the pipeline, before authentication.
    /// </summary>
    public static WebApplication UseServiceDefaults(this WebApplication app)
    {
        // One summary log line per request (method, path, status, duration) instead of many framework lines.
        app.UseSerilogRequestLogging(options =>
            options.GetLevel = (context, _, ex) =>
                ex is not null || context.Response.StatusCode >= 500 ? Serilog.Events.LogEventLevel.Error
                : IsHealthCheck(context) ? Serilog.Events.LogEventLevel.Verbose
                : Serilog.Events.LogEventLevel.Information);

        app.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = check => check.Tags.Contains(LiveTag) });
        app.MapHealthChecks(ReadyPath);

        return app;
    }

    private static bool IsHealthCheck(HttpContext context) => context.Request.Path.StartsWithSegments("/health");

    /// <summary>Parses the standard OTEL_EXPORTER_OTLP_HEADERS format: "key1=value1,key2=value2".</summary>
    private static Dictionary<string, string> ParseOtlpHeaders(string? headers) =>
        (headers ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(pair => pair.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => parts[0].Trim(), parts => parts[1].Trim());
}
