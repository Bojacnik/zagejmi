using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Zagejmi.Application.Wallets.Payouts;

namespace Zagejmi.Infrastructure.Wallets;

/// <summary>
///     Periodically sends the emails about payouts.
/// </summary>
public sealed partial class PayoutNoticeService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory scopeFactory;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<PayoutNoticeService> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PayoutNoticeService" /> class.
    /// </summary>
    /// <param name="scopeFactory">Creates a scope per run.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public PayoutNoticeService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<PayoutNoticeService> logger)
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
                await scope.ServiceProvider.GetRequiredService<NotifyPayoutsHandler>().Handle(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One failed run (e.g. the database restarting) must not stop all future runs.
                this.LogRunFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Sending payout emails failed.")]
    private partial void LogRunFailed(Exception exception);
}
