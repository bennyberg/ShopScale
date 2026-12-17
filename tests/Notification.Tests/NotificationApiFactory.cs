using System.Collections.Concurrent;
using MassTransit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ShopScale.NotificationService.Data;
using ShopScale.NotificationService.Domain;
using ShopScale.NotificationService.Senders;
using ShopScale.Testing;
using Testcontainers.PostgreSql;

namespace ShopScale.Notification.Tests;

/// <summary>
/// Runs Notification.Api in memory against a throwaway Postgres, RabbitMQ replaced by the in-memory
/// test harness, and the email/SMS senders replaced by recorders the tests can inspect.
/// </summary>
public class NotificationApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17").Build();

    public RecordingEmailSender Emails { get; } = new();
    public RecordingSmsSender Texts { get; } = new();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // applies migrations at startup
        builder.UseSetting("ConnectionStrings:NotificationDb", _postgres.GetConnectionString());
        builder.UseSetting("ConnectionStrings:RabbitMq", "amqp://unused:unused@localhost:5672");

        builder.ConfigureTestServices(services =>
        {
            services.AddShopScaleTestHarness();
            services.AddSingleton<IEmailSender>(Emails);
            services.AddSingleton<ISmsSender>(Texts);
            // Joins the app's real Serilog pipeline (ReadFrom.Services in ServiceDefaults).
            services.AddSingleton<Serilog.Core.ILogEventSink, LogCapture>();
        });
    }

    /// <summary>Publishes an event and waits until Notification has handled and committed it.</summary>
    public Task PublishAsync(object message) => Services.PublishAndWaitAsync<NotificationDbContext>(message);

    public async Task<UserContact?> FindContactAsync(Guid userId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().UserContacts.AsNoTracking()
            .SingleOrDefaultAsync(c => c.UserId == userId);
    }

    public async Task<List<NotificationLogEntry>> LogForAsync(Guid orderId)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationDbContext>().NotificationLog.AsNoTracking()
            .Where(n => n.OrderId == orderId).ToListAsync();
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

public class RecordingEmailSender : IEmailSender
{
    private readonly ConcurrentQueue<EmailMessage> _sent = new();

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        _sent.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> To(string address) => [.. _sent.Where(m => m.ToAddress == address)];
}

public class RecordingSmsSender : ISmsSender
{
    private readonly ConcurrentQueue<(string Phone, string Text)> _sent = new();

    public Task SendAsync(string phone, string text, CancellationToken ct)
    {
        _sent.Enqueue((phone, text));
        return Task.CompletedTask;
    }

    public IReadOnlyList<string> To(string phone) => [.. _sent.Where(m => m.Phone == phone).Select(m => m.Text)];
}
