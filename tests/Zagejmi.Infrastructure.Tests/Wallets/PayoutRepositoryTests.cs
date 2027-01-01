using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Domain.Wallets;
using Zagejmi.Infrastructure.Wallets.Ctx;
using Zagejmi.Infrastructure.Wallets.Repositories;

namespace Zagejmi.Infrastructure.Tests.Wallets;

/// <summary>
///     Runs the payout storage against a real PostgreSQL (set ZAGEJMI_TEST_POSTGRES, see <see cref="WalletRepositoryTests" />).
/// </summary>
public sealed class PayoutRepositoryTests : IAsyncLifetime
{
    private const string ConnectionVariable = "ZAGEJMI_TEST_POSTGRES";

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Admin = Guid.CreateVersion7();

    private readonly string? serverConnection = Environment.GetEnvironmentVariable(ConnectionVariable);
    private readonly string databaseName = $"zagejmi_test_{Guid.NewGuid():N}";
    private TestContextFactory? factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (this.serverConnection is null)
        {
            return;
        }

        string connection = new NpgsqlConnectionStringBuilder(this.serverConnection) { Database = this.databaseName }
            .ConnectionString;
        this.factory = new TestContextFactory(connection);
        await using WalletsContext context = this.factory.CreateDbContext();
        await context.Database.MigrateAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (this.factory is null)
        {
            return;
        }

        await using WalletsContext context = this.factory.CreateDbContext();
        await context.Database.EnsureDeletedAsync(Ct);
    }

    [Fact]
    public async Task Requesting_takes_the_goins_and_stores_everything()
    {
        (WalletRepository wallets, PayoutRepository payouts) = this.CreateRepositories();
        Account earnings = await PlayerWithEarningsAsync(wallets, 1000);
        Payout payout = NewPayout(earnings, 600) with { FromBonus = 45 };

        Assert.Equal(PayoutWriteOutcome.Saved, await payouts.AddAsync(payout, Take(payout, earnings), Ct));

        Payout stored = (await payouts.GetAsync(payout.Id, Ct))!;
        Assert.True(stored.Number > 0);
        Assert.Equal(payout with { Number = stored.Number }, stored);
        Assert.Equal(400, await BalanceAsync(wallets, earnings));
        Assert.Null(await payouts.GetAsync(Guid.CreateVersion7(), Ct));
    }

    [Fact]
    public async Task Two_requests_at_once_store_one()
    {
        (WalletRepository wallets, PayoutRepository payouts) = this.CreateRepositories();
        Account earnings = await PlayerWithEarningsAsync(wallets, 2000);
        Payout[] requests = [.. Enumerable.Range(0, 4).Select(_ => NewPayout(earnings, 500))];

        PayoutWriteOutcome[] outcomes = await Task.WhenAll(
            requests.Select(p => Task.Run(() => payouts.AddAsync(p, Take(p, earnings), Ct), Ct)));

        Assert.Equal(1, outcomes.Count(o => o == PayoutWriteOutcome.Saved));
        Assert.Equal(3, outcomes.Count(o => o == PayoutWriteOutcome.AlreadyOpen));
        Assert.Equal(1500, await BalanceAsync(wallets, earnings));
    }

    [Fact]
    public async Task More_than_the_balance_stores_nothing()
    {
        (WalletRepository wallets, PayoutRepository payouts) = this.CreateRepositories();
        Account earnings = await PlayerWithEarningsAsync(wallets, 550);
        Payout payout = NewPayout(earnings, 600);

        Assert.Equal(PayoutWriteOutcome.InsufficientFunds, await payouts.AddAsync(payout, Take(payout, earnings), Ct));

        Assert.Null(await payouts.GetAsync(payout.Id, Ct));
        Assert.Equal(550, await BalanceAsync(wallets, earnings));
    }

    [Fact]
    public async Task Cancelling_while_the_admin_starts_lets_one_win()
    {
        (WalletRepository wallets, PayoutRepository payouts) = this.CreateRepositories();
        Account earnings = await PlayerWithEarningsAsync(wallets, 600);
        Payout payout = NewPayout(earnings, 600);
        await payouts.AddAsync(payout, Take(payout, earnings), Ct);
        Payout stored = (await payouts.GetAsync(payout.Id, Ct))!;
        (Payout cancelled, LedgerTransaction money) = stored.Cancel(earnings, Now);

        PayoutWriteOutcome[] outcomes = await Task.WhenAll(
            Task.Run(() => payouts.SaveAsync(stored.StartSending(Admin), null, Ct), Ct),
            Task.Run(() => payouts.SaveAsync(cancelled, money, Ct), Ct));

        Assert.Equal([PayoutWriteOutcome.Saved, PayoutWriteOutcome.Changed], outcomes.Order());
        PayoutStatus status = (await payouts.GetAsync(payout.Id, Ct))!.Status;
        Assert.Equal(status == PayoutStatus.Cancelled ? 600 : 0, await BalanceAsync(wallets, earnings));
    }

    [Fact]
    public async Task Rejecting_returns_the_goins_and_allows_a_new_request()
    {
        (WalletRepository wallets, PayoutRepository payouts) = this.CreateRepositories();
        Account earnings = await PlayerWithEarningsAsync(wallets, 600);
        Payout first = NewPayout(earnings, 600);
        await payouts.AddAsync(first, Take(first, earnings), Ct);
        first = (await payouts.GetAsync(first.Id, Ct))!;
        (Payout rejected, LedgerTransaction money) = first.Reject(Admin, "Účet neexistuje.", earnings, Now);

        Assert.Equal(PayoutWriteOutcome.Saved, await payouts.SaveAsync(rejected, money, Ct));

        Assert.Equal(600, await BalanceAsync(wallets, earnings));
        Payout stored = (await payouts.GetAsync(first.Id, Ct))!;
        Assert.Equal(rejected with { Version = 1 }, stored);
        Payout second = NewPayout(earnings, 500);
        Assert.Equal(PayoutWriteOutcome.Saved, await payouts.AddAsync(second, Take(second, earnings), Ct));
        Assert.True((await payouts.GetAsync(second.Id, Ct))!.Number > stored.Number);
    }

    [Fact]
    public async Task Lists_show_the_right_payouts()
    {
        (WalletRepository wallets, PayoutRepository payouts) = this.CreateRepositories();
        Account earnings = await PlayerWithEarningsAsync(wallets, 2000);
        Account other = await PlayerWithEarningsAsync(wallets, 2000);
        Payout paid = NewPayout(earnings, 700);
        await payouts.AddAsync(paid, Take(paid, earnings), Ct);
        await payouts.SaveAsync((await payouts.GetAsync(paid.Id, Ct))!.StartSending(Admin), null, Ct);
        await payouts.SaveAsync((await payouts.GetAsync(paid.Id, Ct))!.MarkPaid(Admin, Now), null, Ct);
        Payout open = NewPayout(earnings, 500) with { CreatedAt = Now.AddHours(2) };
        await payouts.AddAsync(open, Take(open, earnings), Ct);
        Payout othersOpen = NewPayout(other, 500) with { CreatedAt = Now.AddHours(1) };
        await payouts.AddAsync(othersOpen, Take(othersOpen, other), Ct);

        Assert.Equal([open.Id, paid.Id], (await payouts.GetForPlayerAsync(paid.PlayerProfileId, 10, Ct)).Select(p => p.Id));
        Assert.Equal([open.Id], (await payouts.GetForPlayerAsync(paid.PlayerProfileId, 1, Ct)).Select(p => p.Id));
        Assert.Equal([othersOpen.Id, open.Id], (await payouts.GetOpenAsync(Ct)).Select(p => p.Id));
        Assert.Equal(700, await payouts.GetPaidTotalAsync(paid.PlayerProfileId, Ct));
        Assert.Equal(0, await payouts.GetPaidTotalAsync(othersOpen.PlayerProfileId, Ct));
    }

    [Fact]
    public async Task Emails_are_due_once_per_status()
    {
        (WalletRepository wallets, PayoutRepository payouts) = this.CreateRepositories();
        Account earnings = await PlayerWithEarningsAsync(wallets, 600);
        Payout payout = NewPayout(earnings, 600);
        await payouts.AddAsync(payout, Take(payout, earnings), Ct);

        Payout due = Assert.Single(await payouts.GetToNotifyAsync(Now, 10, Ct));
        await payouts.SaveAsync(due with { NotifiedStatus = due.Status }, null, Ct);
        Assert.Empty(await payouts.GetToNotifyAsync(Now, 10, Ct));

        await payouts.SaveAsync((await payouts.GetAsync(payout.Id, Ct))!.StartSending(Admin), null, Ct);
        Assert.Empty(await payouts.GetToNotifyAsync(Now, 10, Ct));

        await payouts.SaveAsync((await payouts.GetAsync(payout.Id, Ct))!.MarkPaid(Admin, Now), null, Ct);
        Assert.Equal(PayoutStatus.Paid, Assert.Single(await payouts.GetToNotifyAsync(Now, 10, Ct)).Status);
    }

    [Fact]
    public async Task Failed_email_is_due_again_later()
    {
        (WalletRepository wallets, PayoutRepository payouts) = this.CreateRepositories();
        Account earnings = await PlayerWithEarningsAsync(wallets, 600);
        Payout payout = NewPayout(earnings, 600);
        await payouts.AddAsync(payout, Take(payout, earnings), Ct);
        Payout stored = (await payouts.GetAsync(payout.Id, Ct))!;
        await payouts.SaveAsync(stored with { NotifyFailures = 2, NotifyAfter = Now.AddMinutes(5) }, null, Ct);

        Assert.Empty(await payouts.GetToNotifyAsync(Now.AddMinutes(4), 10, Ct));
        Assert.Equal(2, Assert.Single(await payouts.GetToNotifyAsync(Now.AddMinutes(5), 10, Ct)).NotifyFailures);
    }

    [Fact]
    public async Task Earnings_know_the_part_paid_from_bonuses()
    {
        (WalletRepository wallets, PayoutRepository payouts) = this.CreateRepositories();
        Guid customerId = Guid.CreateVersion7();
        Account bonus = await wallets.GetOrOpenAccountAsync(customerId, AccountKind.CustomerBonus, Ct);
        BonusGrant grant = BonusGrant.Create(customerId, new Goin(50), "Bonus", Now, BonusGrant.DefaultLifetime);
        await wallets.PostAsync(LedgerTransaction.Reward(grant, bonus, $"test:{grant.Id}"), grant, Ct);
        Account earnings = await wallets.GetOrOpenAccountAsync(Guid.CreateVersion7(), AccountKind.PlayerEarnings, Ct);
        await EarnAsync(wallets, earnings, customerId, new EscrowFunding(100, [new BonusPart(grant.Id, 50)]), 15, Now.AddDays(1));
        await EarnAsync(wallets, earnings, Guid.CreateVersion7(), new EscrowFunding(200, []), 20, Now);

        // A payout is not an earning.
        Account other = await PlayerWithEarningsAsync(wallets, 600);
        Payout payout = NewPayout(other, 500);
        await payouts.AddAsync(payout, Take(payout, other), Ct);

        Assert.Empty(await payouts.GetEarningsAsync(Guid.CreateVersion7(), Ct));

        Assert.Equal(
            [new PlayerEarning(Now, 180, 0), new PlayerEarning(Now.AddDays(1), 135, 35)],
            await payouts.GetEarningsAsync(earnings.OwnerProfileId!.Value, Ct));
        Assert.Equal(600, Assert.Single(await payouts.GetEarningsAsync(other.OwnerProfileId!.Value, Ct)).Goins);
    }

    private static Payout NewPayout(Account earnings, long goins) => new()
    {
        Id = Guid.CreateVersion7(),
        PlayerProfileId = earnings.OwnerProfileId!.Value,
        Goins = goins,
        FromBonus = 0,
        CreatedAt = Now,
        ProtectedAccount = "encrypted",
        AccountEnding = "5399",
    };

    private static LedgerTransaction Take(Payout payout, Account earnings) =>
        LedgerTransaction.Payout(payout.Id, payout.Goins, earnings, Now);

    private static async Task<long> BalanceAsync(WalletRepository wallets, Account account) =>
        (await wallets.GetAccountsAsync(account.OwnerProfileId!.Value, Ct)).Single(a => a.Id == account.Id).Balance;

    private static async Task<Account> PlayerWithEarningsAsync(WalletRepository wallets, long goins)
    {
        Account earnings = await wallets.GetOrOpenAccountAsync(Guid.CreateVersion7(), AccountKind.PlayerEarnings, Ct);
        await EarnAsync(wallets, earnings, Guid.CreateVersion7(), new EscrowFunding(goins, []), 0, Now);
        return earnings;
    }

    private static async Task EarnAsync(
        WalletRepository wallets,
        Account earnings,
        Guid customerId,
        EscrowFunding funding,
        long fee,
        DateTimeOffset at)
    {
        Account paid = await wallets.GetOrOpenAccountAsync(customerId, AccountKind.CustomerPaid, Ct);
        Account bonus = await wallets.GetOrOpenAccountAsync(customerId, AccountKind.CustomerBonus, Ct);
        Guid orderId = Guid.CreateVersion7();
        LedgerTransaction[] steps =
        [
            LedgerTransaction.TopUp(Guid.CreateVersion7(), funding.Paid, paid, at),
            LedgerTransaction.OrderPayment(orderId, "Duo", funding, paid, bonus, at),
            LedgerTransaction.OrderPayout(orderId, "Duo", funding, fee, earnings, at),
        ];
        foreach (LedgerTransaction step in steps)
        {
            Assert.Equal(PostOutcome.Posted, await wallets.PostAsync(step, null, Ct));
        }
    }

    private (WalletRepository Wallets, PayoutRepository Payouts) CreateRepositories()
    {
        Assert.SkipWhen(this.factory is null, $"{ConnectionVariable} is not set.");
        return (new WalletRepository(this.factory!, TimeProvider.System), new PayoutRepository(this.factory!));
    }

    private sealed class TestContextFactory(string connection) : IDbContextFactory<WalletsContext>
    {
        public WalletsContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<WalletsContext>()
                .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "wallets"))
                .Options);
    }
}
