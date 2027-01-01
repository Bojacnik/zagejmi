using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Wallets.TopUps;

/// <summary>
///     Stores purchases of Goins.
/// </summary>
public interface ITopUpRepository
{
    /// <summary>
    ///     Stores a new top-up.
    /// </summary>
    /// <param name="topUp">The top-up.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when it is stored.</returns>
    Task AddAsync(TopUp topUp, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets a top-up.
    /// </summary>
    /// <param name="id">The identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The top-up, or <see langword="null" />.</returns>
    Task<TopUp?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Finds the top-up a payment belongs to.
    /// </summary>
    /// <param name="paymentId">The provider's identifier of the payment.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The top-up's identifier, or <see langword="null" />.</returns>
    Task<Guid?> FindByPaymentAsync(string paymentId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Stores a changed top-up and posts its ledger transactions in one step, only over the version it was made from.
    /// </summary>
    /// <param name="topUp">The top-up, still with the version it was read in.</param>
    /// <param name="money">The movements, in order.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether it was stored.</returns>
    Task<TopUpWriteOutcome> SaveAsync(
        TopUp topUp,
        IReadOnlyList<LedgerTransaction> money,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets open top-ups that nobody looked up for a while, the longest waiting first.
    /// </summary>
    /// <param name="before">Only those started and last looked up before this time.</param>
    /// <param name="take">The most to return.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The top-ups.</returns>
    Task<IReadOnlyList<TopUp>> GetUnfinishedAsync(DateTimeOffset before, int take, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets top-ups with a debt, oldest first.
    /// </summary>
    /// <param name="customerProfileId">Only this customer's, or <see langword="null" /> for all.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The top-ups.</returns>
    Task<IReadOnlyList<TopUp>> GetWithDebtAsync(Guid? customerProfileId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Counts the top-ups a customer started since a time.
    /// </summary>
    /// <param name="customerProfileId">The customer.</param>
    /// <param name="since">The time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The count.</returns>
    Task<int> CountStartedAsync(Guid customerProfileId, DateTimeOffset since, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets how many Goins the customer's started top-ups may still bring.
    /// </summary>
    /// <param name="customerProfileId">The customer profile.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The sum of Goins in top-ups that are neither paid nor expired.</returns>
    Task<long> GetOpenTotalAsync(Guid customerProfileId, CancellationToken cancellationToken = default);
}
