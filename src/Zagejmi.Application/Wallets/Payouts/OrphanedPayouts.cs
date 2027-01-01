using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     Takes back a payout requested at the moment its player's account was being deleted. The deletion calls it after the
///     user is gone and the request after the payout is stored when the user is gone, so one of them always sees the other.
/// </summary>
internal static class OrphanedPayouts
{
    /// <summary>
    ///     Cancels the player's request unless an admin has already started sending the money.
    /// </summary>
    /// <param name="playerProfileId">The player whose account is gone.</param>
    /// <param name="walletRepository">The wallet repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="now">The current time.</param>
    /// <returns>A task that completes when no request is waiting.</returns>
    public static async Task CancelAsync(
        Guid playerProfileId,
        IWalletRepository walletRepository,
        IPayoutRepository payoutRepository,
        DateTimeOffset now)
    {
        // Not cancellable: the account is already gone, so nobody would come back to finish this.
        PayoutWriteOutcome outcome;
        do
        {
            IReadOnlyList<Payout> newest = await payoutRepository.GetForPlayerAsync(playerProfileId, 1, CancellationToken.None);
            if (newest.SingleOrDefault() is not { Status: PayoutStatus.Requested } payout)
            {
                return;
            }

            Account earnings = await walletRepository.GetOrOpenAccountAsync(
                playerProfileId, AccountKind.PlayerEarnings, CancellationToken.None);
            (Payout cancelled, LedgerTransaction money) = payout.Cancel(earnings, now);

            // Changed means that the email job or an admin saved it meanwhile; look again.
            outcome = await payoutRepository.SaveAsync(cancelled, money, CancellationToken.None);
        }
        while (outcome == PayoutWriteOutcome.Changed);
    }
}
