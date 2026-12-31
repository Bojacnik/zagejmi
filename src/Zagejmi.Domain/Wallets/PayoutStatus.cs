namespace Zagejmi.Domain.Wallets;

/// <summary>
///     Where a player's payout is.
/// </summary>
public enum PayoutStatus
{
    /// <summary>
    ///     The player asked for it; the player can still cancel it.
    /// </summary>
    Requested,

    /// <summary>
    ///     An admin is sending the money.
    /// </summary>
    Sending,

    /// <summary>
    ///     The money was sent.
    /// </summary>
    Paid,

    /// <summary>
    ///     An admin refused it, the Goins are back.
    /// </summary>
    Rejected,

    /// <summary>
    ///     The player cancelled it, the Goins are back.
    /// </summary>
    Cancelled,
}
