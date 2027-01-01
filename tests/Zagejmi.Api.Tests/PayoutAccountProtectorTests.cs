using System;

using Microsoft.AspNetCore.DataProtection;

using Xunit;

using Zagejmi.Api.Services;
using Zagejmi.Application.Wallets.Payouts;

namespace Zagejmi.Api.Tests;

public sealed class PayoutAccountProtectorTests
{
    private static readonly PayoutAccount Account = new("Eva Nováková", "19-2000145399/0800");

    [Fact]
    public void Account_is_encrypted_and_read_back()
    {
        PayoutAccountProtector protector = new(new EphemeralDataProtectionProvider());

        string stored = protector.Protect(Account);

        Assert.DoesNotContain("2000145399", stored, StringComparison.Ordinal);
        Assert.DoesNotContain("Eva", stored, StringComparison.Ordinal);
        Assert.Equal(Account, protector.Unprotect(stored));
    }

    [Fact]
    public void Account_is_unreadable_without_the_key()
    {
        string stored = new PayoutAccountProtector(new EphemeralDataProtectionProvider()).Protect(Account);
        PayoutAccountProtector other = new(new EphemeralDataProtectionProvider());

        Assert.Null(other.Unprotect(stored));
        Assert.Null(other.Unprotect("nesmysl"));
        Assert.Null(other.Unprotect(string.Empty));
    }
}
