using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Zagejmi.Application.Orders.Notices;

namespace Zagejmi.Infrastructure.Wallets;

/// <summary>
///     Periodically sends the emails that order changes asked for.
/// </summary>
public sealed partial class OrderNoticeService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    private readonly IServiceScopeFactory scopeFactory;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<OrderNoticeService> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="OrderNoticeService" /> class.
    /// </summary>
    /// <param name="scopeFactory">Creates a scope per run.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public OrderNoticeService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<OrderNoticeService> logger)
    {
        this.scopeFactory = scopeFactory;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(Interval, this.timeProvider);
        do
        {
            try
            {
                await using AsyncServiceScope scope = this.scopeFactory.CreateAsyncScope();
                DeliverOrderNoticesHandler handler = scope.ServiceProvider.GetRequiredService<DeliverOrderNoticesHandler>();
                int sent = await handler.Handle(stoppingToken);
                if (sent > 0)
                {
                    this.LogSent(sent);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One failed run (e.g. the database restarting) must not stop all future runs.
                this.LogRunFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent {Count} order emails.")]
    private partial void LogSent(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending order emails failed.")]
    private partial void LogRunFailed(Exception exception);
}
