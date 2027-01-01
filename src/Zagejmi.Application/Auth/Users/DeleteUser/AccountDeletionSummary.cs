namespace Zagejmi.Application.Auth.Users.DeleteUser;

/// <summary>
///     What happens to a user's orders and Goins when they delete their account.
/// </summary>
/// <param name="OpenOrders">Orders that are cancelled and refunded because their service has not been provided yet.</param>
/// <param name="PaidGoins">Bought Goins in the wallet, including those the cancelled orders return.</param>
/// <param name="BonusGoins">Bonus Goins in the wallet, including those the cancelled orders return.</param>
/// <param name="Earnings">Goins earned as a player that have not been paid out.</param>
/// <param name="PendingGoins">Goins that may still arrive: unconfirmed services, reported orders and unfinished top-ups.</param>
/// <param name="HasOpenPayout">Whether a payout is waiting; the account cannot be deleted until it is closed.</param>
public sealed record AccountDeletionSummary(
    int OpenOrders,
    long PaidGoins,
    long BonusGoins,
    long Earnings,
    long PendingGoins,
    bool HasOpenPayout)
{
    /// <summary>
    ///     Gets a value indicating whether the user loses Goins that are worth money and has to confirm it.
    /// </summary>
    public bool LosesGoins => this.PaidGoins + this.Earnings + this.PendingGoins > 0;
}
