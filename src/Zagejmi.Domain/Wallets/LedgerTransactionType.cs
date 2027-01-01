namespace Zagejmi.Domain.Wallets;

/// <summary>
///     The kinds of operations that move Goins. There is deliberately no general "transfer": every allowed flow has its
///     own type and its own factory method on <see cref="LedgerTransaction" />.
/// </summary>
public enum LedgerTransactionType
{
    /// <summary>
    ///     Bonus Goins granted to a Zákazník wallet from the promo budget (e.g. the sign-up bonus).
    /// </summary>
    Reward,

    /// <summary>
    ///     The unspent rest of a bonus grant returned to the promo budget after it expired.
    /// </summary>
    BonusExpiry,

    /// <summary>
    ///     A customer pays for an order into escrow.
    /// </summary>
    OrderPayment,

    /// <summary>
    ///     A completed order's escrow is paid out to the player, minus the platform fee.
    /// </summary>
    OrderPayout,

    /// <summary>
    ///     A cancelled order's escrow is returned to the customer.
    /// </summary>
    OrderRefund,

    /// <summary>
    ///     A customer bought Goins with real money.
    /// </summary>
    TopUp,

    /// <summary>
    ///     Goins taken back because the payment for them was refunded or disputed.
    /// </summary>
    TopUpReturn,

    /// <summary>
    ///     Goins given again because the returned payment came back (e.g. a dispute was won).
    /// </summary>
    TopUpRestore,

    /// <summary>
    ///     A player asked to get earnings on a bank account.
    /// </summary>
    Payout,

    /// <summary>
    ///     Goins returned to the player because the payout was cancelled or refused.
    /// </summary>
    PayoutReturn,
}
