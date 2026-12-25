using System;
using System.Collections.Generic;

using Zagejmi.Domain.Profiles;

namespace Zagejmi.Application.Wallets.GetWallet;

/// <summary>
///     The balance of one wallet.
/// </summary>
/// <param name="Profile">Whose wallet it is (Zákazník or Hráč).</param>
/// <param name="ProfileId">The owning profile.</param>
/// <param name="PaidBalance">Paid Goins (for a Hráč: all earnings).</param>
/// <param name="BonusBalance">Bonus Goins (always 0 for a Hráč).</param>
/// <param name="ActiveBonuses">The unexpired bonus batches, soonest expiry first.</param>
/// <param name="Debt">Spent Goins whose payment was returned; nothing can be ordered until they are topped up again.</param>
public sealed record WalletView(
    ProfileType Profile,
    Guid ProfileId,
    long PaidBalance,
    long BonusBalance,
    IReadOnlyList<BonusBatchView> ActiveBonuses,
    long Debt)
{
    /// <summary>
    ///     Gets the total spendable balance.
    /// </summary>
    public long Balance => this.PaidBalance + this.BonusBalance;

    /// <summary>
    ///     Says how many Goins have to be topped up before the wallet can pay for something. The debt goes first.
    /// </summary>
    /// <param name="price">The price in Goins.</param>
    /// <returns>The missing Goins, 0 when it can be paid now.</returns>
    public long MissingFor(long price) => Math.Max(0, price - this.Balance) + this.Debt;
}

/// <summary>
///     One unexpired batch of bonus Goins.
/// </summary>
/// <param name="Reason">Why it was granted.</param>
/// <param name="Remaining">How many Goins are left.</param>
/// <param name="ExpiresAt">When the rest expires.</param>
public sealed record BonusBatchView(string Reason, long Remaining, DateTimeOffset ExpiresAt);
