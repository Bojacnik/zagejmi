using System;
using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.AspNetCore.DataProtection;

using Zagejmi.Application.Wallets.Payouts;

namespace Zagejmi.Api.Services;

/// <summary>
///     Encrypts payout accounts with the application's data protection keys. Without the keys the stored accounts are
///     unreadable, so the keys have to be backed up together with the database.
/// </summary>
public sealed class PayoutAccountProtector : IPayoutAccountProtector
{
    private readonly IDataProtector protector;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PayoutAccountProtector" /> class.
    /// </summary>
    /// <param name="provider">The application's data protection.</param>
    public PayoutAccountProtector(IDataProtectionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        this.protector = provider.CreateProtector("Zagejmi.Payouts.Account");
    }

    /// <inheritdoc />
    public string Protect(PayoutAccount account) => this.protector.Protect(JsonSerializer.Serialize(account));

    /// <inheritdoc />
    public PayoutAccount? Unprotect(string protectedAccount)
    {
        try
        {
            return JsonSerializer.Deserialize<PayoutAccount>(this.protector.Unprotect(protectedAccount));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
