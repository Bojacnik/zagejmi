using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Auth.Users.BanUser;
using Zagejmi.Application.Auth.Users.DeleteUser;

namespace Zagejmi.Infrastructure.Auth.Users;

/// <summary>
///     Finishes interrupted bans and account deletions, and hides addresses stored with the sign-up bonus by older versions,
///     when the application starts and then every hour.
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
            await this.RunAsync(this.FinishBansAsync, stoppingToken);
            await this.RunAsync(this.EraseAsync, stoppingToken);
            await this.RunAsync(this.HideClaimsAsync, stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task FinishBansAsync(IServiceProvider services, CancellationToken stoppingToken)
    {
        int finished = await services.GetRequiredService<FinishBansHandler>().Handle(stoppingToken);
        if (finished > 0)
        {
            this.LogBansFinished(finished);
        }
    }

    private async Task EraseAsync(IServiceProvider services, CancellationToken stoppingToken)
    {
        int erased = await services.GetRequiredService<EraseAbandonedAccountsHandler>().Handle(stoppingToken);
        if (erased > 0)
        {
            this.LogErased(erased);
        }
    }

    private async Task HideClaimsAsync(IServiceProvider services, CancellationToken stoppingToken)
    {
        int hidden = await services.GetRequiredService<IUserRepository>().HidePlainBonusClaimsAsync(stoppingToken);
        if (hidden > 0)
        {
            this.LogHidden(hidden);
        }
    }

    private async Task RunAsync(Func<IServiceProvider, CancellationToken, Task> step, CancellationToken stoppingToken)
    {
        try
        {
            await using AsyncServiceScope scope = this.scopeFactory.CreateAsyncScope();
            await step(scope.ServiceProvider, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // One failed run (e.g. the database restarting) must not stop all future runs.
            this.LogRunFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Finished {Count} interrupted bans.")]
    private partial void LogBansFinished(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Erased the data of {Count} deleted accounts.")]
    private partial void LogErased(int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Replaced {Count} readable addresses of bonus claims with fingerprints.")]
    private partial void LogHidden(int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Cleaning up after deleted accounts failed.")]
    private partial void LogRunFailed(Exception exception);
}
