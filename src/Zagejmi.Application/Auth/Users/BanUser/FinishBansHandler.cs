using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Zagejmi.Application.Auth.Users.Abstractions;

namespace Zagejmi.Application.Auth.Users.BanUser;

/// <summary>
///     Finishes bans that stopped halfway and goes over new ones once more. Runs periodically.
/// </summary>
public sealed partial class FinishBansHandler
{
    /// <summary>
    ///     Far more than can ever wait: an admin bans accounts one by one, and only interrupted and new bans are open.
    /// </summary>
    private const int MaxPerRun = 1000;

    private readonly IAccountBanRepository banRepository;
    private readonly BanCompleter completer;
    private readonly ILogger<FinishBansHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FinishBansHandler" /> class.
    /// </summary>
    /// <param name="banRepository">The ban repository.</param>
    /// <param name="completer">Removes everything of a banned account.</param>
    /// <param name="logger">The logger.</param>
    public FinishBansHandler(
        IAccountBanRepository banRepository,
        BanCompleter completer,
        ILogger<FinishBansHandler> logger)
    {
        this.banRepository = banRepository;
        this.completer = completer;
        this.logger = logger;
    }

    /// <summary>
    ///     Finishes the bans that are still open.
    /// </summary>
    /// <param name="cancellationToken">A token to stop before the next ban.</param>
    /// <returns>How many accounts have nothing left.</returns>
    public async Task<int> Handle(CancellationToken cancellationToken = default)
    {
        int finished = 0;
        foreach (Guid userId in await this.banRepository.GetUnfinishedAsync(MaxPerRun, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (await this.completer.CompleteAsync(userId))
                {
                    finished++;
                }
            }
            catch (Exception ex)
            {
                this.LogFinishFailed(ex, userId);
            }
        }

        return finished;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Removing the content of banned user {UserId} failed.")]
    private partial void LogFinishFailed(Exception exception, Guid userId);
}
