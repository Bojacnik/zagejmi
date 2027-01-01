using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     Stores the bank payouts of players.
/// </summary>
public interface IPayoutRepository
{
    /// <summary>
    ///     Stores a new payout and takes its Goins from the wallet in one step.
    /// </summary>
    /// <param name="payout">The payout.</param>
    /// <param name="money">The movement that takes the Goins.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What happened.</returns>
    Task<PayoutWriteOutcome> AddAsync(Payout payout, LedgerTransaction money, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Stores a changed payout and its movement in one step, only over the version it was made from.
    /// </summary>
    /// <param name="payout">The payout, still with the version it was read in.</param>
    /// <param name="money">The movement, or <see langword="null" />.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see cref="PayoutWriteOutcome.Saved" /> or <see cref="PayoutWriteOutcome.Changed" />.</returns>
    Task<PayoutWriteOutcome> SaveAsync(Payout payout, LedgerTransaction? money, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets a payout.
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The payout, or <see langword="null" />.</returns>
    Task<Payout?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets a player's payouts, newest first.
    /// </summary>
    /// <param name="playerProfileId">The player.</param>
    /// <param name="take">The most to return.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The payouts.</returns>
    Task<IReadOnlyList<Payout>> GetForPlayerAsync(Guid playerProfileId, int take, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the payouts waiting for an admin, oldest first.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The payouts.</returns>
    Task<IReadOnlyList<Payout>> GetOpenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the payouts whose current status nobody was emailed about, except those waiting for another try, oldest first.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="take">The most to return.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The payouts.</returns>
    Task<IReadOnlyList<Payout>> GetToNotifyAsync(DateTimeOffset now, int take, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets how many Goins a player was sent in total.
    /// </summary>
    /// <param name="playerProfileId">The player.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of Goins.</returns>
    Task<long> GetPaidTotalAsync(Guid playerProfileId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets what a player earned with each order, oldest first.
    /// </summary>
    /// <param name="playerProfileId">The player.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The earnings.</returns>
    Task<IReadOnlyList<PlayerEarning>> GetEarningsAsync(Guid playerProfileId, CancellationToken cancellationToken = default);
}
