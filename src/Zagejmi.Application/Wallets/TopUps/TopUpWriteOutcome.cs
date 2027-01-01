namespace Zagejmi.Application.Wallets.TopUps;

/// <summary>
///     The result of saving a changed top-up.
/// </summary>
public enum TopUpWriteOutcome
{
    /// <summary>
    ///     The top-up and its movements were stored.
    /// </summary>
    Saved,

    /// <summary>
    ///     The top-up or the wallet changed in the meantime; nothing was stored.
    /// </summary>
    Changed,
}
