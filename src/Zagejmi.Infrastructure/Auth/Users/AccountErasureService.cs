using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Zagejmi.Application.Auth.Users.DeleteUser;

namespace Zagejmi.Infrastructure.Auth.Users;

/// <summary>
///     Finishes interrupted account deletions when the application starts and then every hour.
/// </summary>
public sealed partial class AccountErasureService : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    private readonly IServiceScopeFactory scopeFactory;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<AccountErasureService> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AccountErasureService" /> class.
    /// </summary>
    /// <param name="scopeFactory">Creates a scope per run.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="logger">The logger.</param>
    public AccountErasureService(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<AccountErasureService> logger)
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
                EraseAbandonedAccountsHandler handler = scope.ServiceProvider.GetRequiredService<EraseAbandonedAccountsHandler>();
                int erased = await handler.Handle(stoppingToken);
                if (erased > 0)
                {
                    this.LogProcessed(erased);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Erased the data of {Count} deleted accounts.")]
    private partial void LogProcessed(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Erasing deleted accounts failed.")]
    private partial void LogRunFailed(Exception exception);
}
