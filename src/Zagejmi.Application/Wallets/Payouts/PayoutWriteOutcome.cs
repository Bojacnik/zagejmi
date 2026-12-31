namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     The result of saving a payout.
/// </summary>
public enum PayoutWriteOutcome
{
    /// <summary>
    ///     The payout and its movement were stored.
    /// </summary>
    Saved,

    /// <summary>
    ///     Someone else changed the payout in the meantime; nothing was stored.
    /// </summary>
    Changed,

    /// <summary>
    ///     The player already has an open payout; nothing was stored.
    /// </summary>
    AlreadyOpen,

    /// <summary>
    ///     The wallet does not have enough Goins; nothing was stored.
    /// </summary>
    InsufficientFunds,
}
