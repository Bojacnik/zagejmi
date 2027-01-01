using System;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Auth.Users.DeleteUser;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Profiles.Abstractions;

namespace Zagejmi.Application.Auth.Users.BanUser;

/// <summary>
///     Removes everything of a banned account once the ban is stored. Repeating it is harmless.
/// </summary>
public sealed class BanCompleter
{
    private const int OrderAttempts = 3;

    /// <summary>
    ///     A request that checked the user just before the ban may still save a review or an order after it. A ban therefore
    ///     closes only once no such request can be running; until then the job goes over the account again.
    /// </summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromMinutes(10);

    private readonly IAccountBanRepository banRepository;
    private readonly IProfileEraser profileEraser;
    private readonly OpenOrderCanceller orderCanceller;
    private readonly AccountEraser eraser;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="BanCompleter" /> class.
    /// </summary>
    /// <param name="banRepository">The ban repository.</param>
    /// <param name="profileEraser">Deletes the written reviews.</param>
    /// <param name="orderCanceller">Cancels and refunds the open orders.</param>
    /// <param name="eraser">Removes what every deleted account leaves behind.</param>
    /// <param name="clock">The clock.</param>
    public BanCompleter(
        IAccountBanRepository banRepository,
        IProfileEraser profileEraser,
        OpenOrderCanceller orderCanceller,
        AccountEraser eraser,
        TimeProvider clock)
    {
        this.banRepository = banRepository;
        this.profileEraser = profileEraser;
        this.orderCanceller = orderCanceller;
        this.eraser = eraser;
        this.clock = clock;
    }

    /// <summary>
    ///     Deletes the written reviews, cancels the open orders and erases the account.
    /// </summary>
    /// <param name="userId">The banned user.</param>
    /// <returns><see langword="true" /> when nothing is left now.</returns>
    public async Task<bool> CompleteAsync(Guid userId)
    {
        // Reviews go first: nothing else would delete them if a later step kept failing, while the erasing has its own job.
        await this.profileEraser.DeleteWrittenReviewsAsync(userId, CancellationToken.None);

        bool cancelled = false;
        for (int attempt = 0; attempt < OrderAttempts && !cancelled; attempt++)
        {
            cancelled = await this.orderCanceller.CancelAsync(userId);
        }

        await this.eraser.EraseAsync(userId, CancellationToken.None);
        DateTimeOffset now = this.clock.GetUtcNow();
        if (cancelled && await this.banRepository.GetAsync(userId, CancellationToken.None) is { } ban && ban.BannedAt + SettleTime <= now)
        {
            await this.banRepository.FinishAsync(userId, now, CancellationToken.None);
        }

        return cancelled;
    }
}
