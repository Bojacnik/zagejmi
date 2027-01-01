using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;

namespace Zagejmi.Application.Auth.Users.DeleteUser;

/// <summary>
///     Finishes account deletions that stopped halfway, removes messages of deleted accounts once their orders are closed
///     and deletes pictures that are still left. Runs periodically.
/// </summary>
public sealed partial class EraseAbandonedAccountsHandler
{
    private const int BatchSize = 50;

    /// <summary>
    ///     A registration stores the user and the profile one after the other; this keeps the job away from it.
    /// </summary>
    private static readonly TimeSpan MinimumAge = TimeSpan.FromHours(1);

    private readonly IProfileEraser profileEraser;
    private readonly AccountEraser eraser;
    private readonly IOrderMessageRepository messageRepository;
    private readonly TimeProvider clock;
    private readonly ILogger<EraseAbandonedAccountsHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EraseAbandonedAccountsHandler" /> class.
    /// </summary>
    /// <param name="profileEraser">Finds profiles without a user.</param>
    /// <param name="eraser">Removes what a user leaves behind.</param>
    /// <param name="messageRepository">The message repository.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="logger">The logger.</param>
    public EraseAbandonedAccountsHandler(
        IProfileEraser profileEraser,
        AccountEraser eraser,
        IOrderMessageRepository messageRepository,
        TimeProvider clock,
        ILogger<EraseAbandonedAccountsHandler> logger)
    {
        this.profileEraser = profileEraser;
        this.eraser = eraser;
        this.messageRepository = messageRepository;
        this.clock = clock;
        this.logger = logger;
    }

    /// <summary>
    ///     Erases every abandoned account.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>How many accounts were erased.</returns>
    public async Task<int> Handle(CancellationToken cancellationToken = default)
    {
        int erased = await this.EraseAbandonedAsync(cancellationToken);

        // Messages of a finished or reported order stay as evidence until it is closed, even when their author is gone.
        IReadOnlyList<Guid> erasedProfiles = await this.profileEraser.GetErasedProfileIdsAsync(cancellationToken);
        await this.messageRepository.RemoveFromClosedAsync(erasedProfiles, cancellationToken);
        await this.eraser.DeleteUnusedPicturesAsync(erasedProfiles, cancellationToken);
        return erased;
    }

    private async Task<int> EraseAbandonedAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset createdBefore = this.clock.GetUtcNow() - MinimumAge;
        int erased = 0;
        while (true)
        {
            IReadOnlyList<Guid> abandoned = await this.profileEraser.GetAbandonedUserIdsAsync(
                createdBefore,
                BatchSize,
                cancellationToken);
            int erasedInBatch = 0;
            foreach (Guid userId in abandoned)
            {
                try
                {
                    await this.eraser.EraseAsync(userId, cancellationToken);
                    erasedInBatch++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    this.LogEraseFailed(ex, userId);
                }
            }

            erased += erasedInBatch;

            // A batch where nothing worked would come back unchanged; stop instead of looping.
            if (abandoned.Count < BatchSize || erasedInBatch == 0)
            {
                return erased;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Erasing the data of deleted user {UserId} failed.")]
    private partial void LogEraseFailed(Exception exception, Guid userId);
}
