using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ShopScale.Gateway.Tests;

/// <summary>What a backend service saw. The echo backend returns this as JSON.</summary>
public record EchoResponse(string Service, string Method, string Path, string Query, string? Authorization, string? TraceParent);

/// <summary>
/// A tiny real HTTP server standing in for one service. The gateway forwards to it over the
/// network, exactly as it would to the real service, and it echoes what it received.
/// A request to ".../make-location" answers 201 with an internal-looking Location header.
/// </summary>
public sealed class EchoBackend(string service) : IAsyncDisposable
{
    private WebApplication? _app;
    public string Url { get; private set; } = "";
    public int RequestCount;

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0"); // any free port
        builder.Logging.ClearProviders();
        _app = builder.Build();

        _app.Run(async context =>
        {
            Interlocked.Increment(ref RequestCount);
            var request = context.Request;
            if (request.Path.Value!.EndsWith("/make-location"))
            {
                context.Response.StatusCode = StatusCodes.Status201Created;
                context.Response.Headers.Location = $"http://{request.Host}/products/42";
            }

            await context.Response.WriteAsJsonAsync(new EchoResponse(
                service, request.Method, request.Path, request.QueryString.Value ?? "",
                request.Headers.Authorization.FirstOrDefault(), request.Headers["traceparent"].FirstOrDefault()));
        });

        await _app.StartAsync();
        Url = _app.Urls.Single();
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
            await _app.DisposeAsync();
    }
}
