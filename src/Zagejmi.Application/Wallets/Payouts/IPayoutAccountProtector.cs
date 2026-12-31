namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     Where a payout goes.
/// </summary>
/// <param name="Holder">The name of the account holder.</param>
/// <param name="Number">The account number.</param>
public sealed record PayoutAccount(string Holder, string Number)
{
    /// <summary>
    ///     Keeps the details out of logs.
    /// </summary>
    /// <returns>The type name only.</returns>
    public override string ToString() => nameof(PayoutAccount);
}

/// <summary>
///     Encrypts the accounts of payouts for storage.
/// </summary>
public interface IPayoutAccountProtector
{
    /// <summary>
    ///     Encrypts an account.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <returns>The encrypted text.</returns>
    string Protect(PayoutAccount account);

    /// <summary>
    ///     Decrypts an account.
    /// </summary>
    /// <param name="protectedAccount">The encrypted text.</param>
    /// <returns>The account, or <see langword="null" /> when it cannot be read (e.g. the key is gone).</returns>
    PayoutAccount? Unprotect(string protectedAccount);
}
