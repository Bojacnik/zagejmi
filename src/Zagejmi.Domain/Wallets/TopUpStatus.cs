namespace Zagejmi.Domain.Wallets;

/// <summary>
///     Where a purchase of Goins is.
/// </summary>
public enum TopUpStatus
{
    /// <summary>
    ///     The customer has not paid yet.
    /// </summary>
    Open,

    /// <summary>
    ///     Paid, the Goins are credited.
    /// </summary>
    Paid,

    /// <summary>
    ///     The payment page closed without a payment.
    /// </summary>
    Expired,
}
