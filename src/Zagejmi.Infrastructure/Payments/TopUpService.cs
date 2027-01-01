using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Zagejmi.Application.Wallets.TopUps;

namespace Zagejmi.Infrastructure.Payments;

/// <summary>
///     Periodically finishes payments, collects debts and reports them.
/// </summary>
public sealed partial class TopUpService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly IServiceScopeFactory scopeFactory;
    private readonly StripeAccess access;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<TopUpService> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TopUpService" /> class.
    /// </summary>
    /// <param name="scopeFactory">Creates a scope per run.</param>
    /// <param name="access">Whether Stripe may be used.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public TopUpService(
        IServiceScopeFactory scopeFactory,
        StripeAccess access,
        TimeProvider timeProvider,
        ILogger<TopUpService> logger)
    {
        this.scopeFactory = scopeFactory;
        this.access = access;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (this.access.Problem is { } problem)
        {
            this.LogRefused(problem);
        }

        using PeriodicTimer timer = new(Interval, this.timeProvider);
        do
        {
            try
            {
                await using AsyncServiceScope scope = this.scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ProcessTopUpsHandler>().Handle(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One failed run (e.g. the database restarting) must not stop all future runs.
                this.LogRunFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Top-ups are turned off: {Problem}")]
    private partial void LogRefused(string problem);

    [LoggerMessage(Level = LogLevel.Error, Message = "Processing top-ups failed.")]
    private partial void LogRunFailed(Exception exception);
}
