using System;
using System.Linq;

using Xunit;

using Zagejmi.Domain.Wallets;

namespace Zagejmi.Domain.Tests.Wallets;

public sealed class PayoutTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Admin = Guid.CreateVersion7();

    private readonly Account earnings = Account.OpenForProfile(AccountKind.PlayerEarnings, Guid.CreateVersion7());

    [Fact]
    public void Earnings_can_be_paid_out_after_fourteen_days()
    {
        PlayerEarning[] earned = [new(Now.AddDays(-14), 900, 0), new(Now.AddDays(-13), 340, 0)];

        Assert.Equal(900, Payout.Available(1240, earned, Now));
    }

    [Fact]
    public void Available_is_never_negative()
    {
        Assert.Equal(0, Payout.Available(100, [new PlayerEarning(Now, 340, 0)], Now));
    }

    [Theory]
    [InlineData(0, 600, 45)]
    [InlineData(0, 20, 20)]
    [InlineData(135, 500, 0)]
    [InlineData(635, 20, 20)]
    [InlineData(20, 100, 25)]
    [InlineData(0, 725, 85)]
    public void Bonus_share_counts_from_the_oldest_earnings(long alreadyPaid, long goins, long expected)
    {
        PlayerEarning[] earned = [new(Now, 135, 45), new(Now, 500, 0), new(Now, 90, 40)];

        Assert.Equal(expected, Payout.BonusShare(earned, alreadyPaid, goins));
    }

    [Fact]
    public void Request_moves_the_goins_out_of_the_earnings()
    {
        Payout payout = this.Request();

        LedgerTransaction money = LedgerTransaction.Payout(payout.Id, payout.Goins, this.earnings, Now);

        Assert.Equal(LedgerTransactionType.Payout, money.Type);
        Assert.Equal(-600, Sum(money, AccountKind.PlayerEarnings));
        Assert.Equal(600, Sum(money, AccountKind.PayoutClearing));
    }

    [Fact]
    public void Only_a_players_earnings_can_be_paid_out()
    {
        Account customer = Account.OpenForProfile(AccountKind.CustomerPaid, Guid.CreateVersion7());

        Assert.Throws<ArgumentException>(() => LedgerTransaction.Payout(Guid.CreateVersion7(), 600, customer, Now));
    }

    [Fact]
    public void Cancelling_returns_everything_and_forgets_the_account()
    {
        (Payout cancelled, LedgerTransaction money) = this.Request().Cancel(this.earnings, Now);

        Assert.Equal(PayoutStatus.Cancelled, cancelled.Status);
        Assert.Equal(Now, cancelled.ClosedAt);
        Assert.False(cancelled.IsOpen);
        Assert.Null(cancelled.ProtectedAccount);
        Assert.Empty(cancelled.AccountEnding);
        Assert.Equal(LedgerTransactionType.PayoutReturn, money.Type);
        Assert.Equal(600, Sum(money, AccountKind.PlayerEarnings));
        Assert.Equal(-600, Sum(money, AccountKind.PayoutClearing));
    }

    [Fact]
    public void Cancelling_is_not_possible_once_the_admin_started()
    {
        Payout sending = this.Request().StartSending(Admin);

        Assert.True(sending.IsOpen);
        Assert.Throws<InvalidOperationException>(() => sending.Cancel(this.earnings, Now));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rejecting_returns_everything_and_keeps_the_reason(bool started)
    {
        Payout payout = this.Request();
        if (started)
        {
            payout = payout.StartSending(Admin);
        }

        (Payout rejected, LedgerTransaction money) = payout.Reject(Admin, " Účet neexistuje. ", this.earnings, Now);

        Assert.Equal(PayoutStatus.Rejected, rejected.Status);
        Assert.Equal("Účet neexistuje.", rejected.RejectReason);
        Assert.Equal(Admin, rejected.HandledByUserId);
        Assert.Null(rejected.ProtectedAccount);
        Assert.Empty(rejected.AccountEnding);
        Assert.Equal(600, Sum(money, AccountKind.PlayerEarnings));
    }

    [Fact]
    public void Rejecting_needs_a_reason()
    {
        Assert.Throws<ArgumentException>(() => this.Request().Reject(Admin, " ", this.earnings, Now));
    }

    [Fact]
    public void Sent_payout_keeps_the_account_and_is_final()
    {
        Payout paid = this.Request().StartSending(Admin).MarkPaid(Admin, Now);

        Assert.Equal(PayoutStatus.Paid, paid.Status);
        Assert.Equal("secret", paid.ProtectedAccount);
        Assert.Throws<InvalidOperationException>(() => paid.MarkPaid(Admin, Now));
        Assert.Throws<InvalidOperationException>(() => paid.Reject(Admin, "Pozdě", this.earnings, Now));
    }

    [Fact]
    public void Payout_has_to_be_started_before_it_is_sent()
    {
        Assert.Throws<InvalidOperationException>(() => this.Request().MarkPaid(Admin, Now));
        Assert.Throws<InvalidOperationException>(() => this.Request().StartSending(Admin).StartSending(Admin));
    }

    private static long Sum(LedgerTransaction transaction, AccountKind kind) =>
        transaction.Entries.Where(e => e.AccountKind == kind).Sum(e => e.Amount);

    private Payout Request() => new()
    {
        Id = Guid.CreateVersion7(),
        PlayerProfileId = this.earnings.OwnerProfileId!.Value,
        Goins = 600,
        FromBonus = 0,
        CreatedAt = Now,
        ProtectedAccount = "secret",
        AccountEnding = "5399",
    };
}
