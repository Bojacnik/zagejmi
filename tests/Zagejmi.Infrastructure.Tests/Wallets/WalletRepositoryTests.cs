using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Application.Wallets.TopUps;
using Zagejmi.Domain.Wallets;
using Zagejmi.Infrastructure.Wallets.Ctx;
using Zagejmi.Infrastructure.Wallets.Repositories;

namespace Zagejmi.Infrastructure.Tests.Wallets;

/// <summary>
///     Runs against a real PostgreSQL. Set ZAGEJMI_TEST_POSTGRES to a connection string of a server where the user may
///     create databases (e.g. the docker-compose one); each test class run uses its own throw-away database.
/// </summary>
public sealed class WalletRepositoryTests : IAsyncLifetime
{
    private const string ConnectionVariable = "ZAGEJMI_TEST_POSTGRES";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly string? serverConnection = Environment.GetEnvironmentVariable(ConnectionVariable);
    private readonly string databaseName = $"zagejmi_test_{Guid.NewGuid():N}";
    private TestContextFactory? factory;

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
    public async Task Opening_the_same_account_concurrently_yields_one_account()
    {
        WalletRepository repository = this.CreateRepository();
        Guid profileId = Guid.CreateVersion7();

        Account[] opened = await Task.WhenAll(Enumerable.Range(0, 10).Select(
            _ => repository.GetOrOpenAccountAsync(profileId, AccountKind.CustomerBonus, Ct)));

        Assert.Single(opened.Select(a => a.Id).Distinct());
        Assert.Single(await repository.GetAccountsAsync(profileId, Ct));
    }

    [Fact]
    public async Task Reward_credits_the_wallet_and_grant_once_even_when_posted_twice()
    {
        WalletRepository repository = this.CreateRepository();
        Guid profileId = Guid.CreateVersion7();
        Account bonus = await repository.GetOrOpenAccountAsync(profileId, AccountKind.CustomerBonus, Ct);

        BonusGrant first = NewGrant(profileId, 50);
        BonusGrant retry = NewGrant(profileId, 50);

        Assert.Equal(PostOutcome.Posted, await repository.PostAsync(LedgerTransaction.Reward(first, bonus, "signup:1"), first, Ct));
        Assert.Equal(PostOutcome.AlreadyPosted, await repository.PostAsync(LedgerTransaction.Reward(retry, bonus, "signup:1"), retry, Ct));

        Assert.Equal(50, (await repository.GetAccountsAsync(profileId, Ct)).Single().Balance);
        BonusGrant stored = Assert.Single(await repository.GetActiveGrantsAsync(profileId, Now, Ct));
        Assert.Equal(first.Id, stored.Id);
        Assert.Equal(new Goin(50), stored.Remaining);
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task Concurrent_rewards_never_lose_an_update()
    {
        WalletRepository repository = this.CreateRepository();
        Guid profileId = Guid.CreateVersion7();
        Account bonus = await repository.GetOrOpenAccountAsync(profileId, AccountKind.CustomerBonus, Ct);

        PostOutcome[] outcomes = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
        {
            BonusGrant grant = NewGrant(profileId, 10);
            return repository.PostAsync(LedgerTransaction.Reward(grant, bonus, $"reward:{i}"), grant, Ct);
        }));

        Assert.All(outcomes, o => Assert.Equal(PostOutcome.Posted, o));
        Assert.Equal(200, (await repository.GetAccountsAsync(profileId, Ct)).Single().Balance);
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task Posting_that_would_overdraw_a_wallet_changes_nothing()
    {
        WalletRepository repository = this.CreateRepository();
        Guid profileId = Guid.CreateVersion7();
        Account bonus = await repository.GetOrOpenAccountAsync(profileId, AccountKind.CustomerBonus, Ct);
        BonusGrant grant = NewGrant(profileId, 50);
        await repository.PostAsync(LedgerTransaction.Reward(grant, bonus, "k"), grant, Ct);

        // A stale copy of the grant that believes 60 are left.
        BonusGrant stale = BonusGrant.Restore(grant.Id, profileId, new Goin(60), new Goin(60), grant.Reason, Now, Now.AddDays(1));
        PostOutcome outcome = await repository.PostAsync(LedgerTransaction.BonusExpiry(stale, bonus, Now.AddDays(2)), null, Ct);

        Assert.Equal(PostOutcome.InsufficientFunds, outcome);
        Assert.Equal(50, (await repository.GetAccountsAsync(profileId, Ct)).Single().Balance);
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task Expiry_returns_the_rest_and_shows_in_the_history()
    {
        WalletRepository repository = this.CreateRepository();
        Guid profileId = Guid.CreateVersion7();
        Account bonus = await repository.GetOrOpenAccountAsync(profileId, AccountKind.CustomerBonus, Ct);
        BonusGrant grant = NewGrant(profileId, 50);
        await repository.PostAsync(LedgerTransaction.Reward(grant, bonus, "k"), grant, Ct);

        DateTimeOffset later = grant.ExpiresAt.AddMinutes(1);
        BonusGrant due = Assert.Single(await repository.GetExpiredGrantsAsync(later, 10, Ct), g => g.CustomerProfileId == profileId);
        Assert.Equal(PostOutcome.Posted, await repository.PostAsync(LedgerTransaction.BonusExpiry(due, bonus, later), null, Ct));

        Assert.Equal(0, (await repository.GetAccountsAsync(profileId, Ct)).Single().Balance);
        Assert.DoesNotContain(await repository.GetExpiredGrantsAsync(later, 100, Ct), g => g.CustomerProfileId == profileId);

        IReadOnlyList<WalletHistoryItem> history = await repository.GetHistoryAsync([bonus.Id], 0, 10, Ct);
        Assert.Collection(
            history,
            newest =>
            {
                Assert.Equal(LedgerTransactionType.BonusExpiry, newest.Type);
                Assert.Equal(-50, newest.BonusChange);
                Assert.Equal(0, newest.PaidChange);
            },
            oldest =>
            {
                Assert.Equal(LedgerTransactionType.Reward, oldest.Type);
                Assert.Equal(50, oldest.BonusChange);
            });
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task Simultaneous_saves_of_a_paid_top_up_credit_it_once()
    {
        WalletRepository wallets = this.CreateRepository();
        TopUpRepository topUps = new(this.factory!);
        Guid profileId = Guid.CreateVersion7();
        Account paid = await wallets.GetOrOpenAccountAsync(profileId, AccountKind.CustomerPaid, Ct);
        TopUp open = new() { Id = Guid.CreateVersion7(), CustomerProfileId = profileId, Goins = 250, CreatedAt = Now };
        await topUps.AddAsync(open, Ct);

        TopUp bought = open.Pay("pi_1", Now);
        TopUpWriteOutcome[] outcomes = await Task.WhenAll(Enumerable.Range(0, 8).Select(
            _ => topUps.SaveAsync(bought, [LedgerTransaction.TopUp(open.Id, 250, paid, Now)], Ct)));

        Assert.Single(outcomes, o => o == TopUpWriteOutcome.Saved);
        Assert.Equal(250, (await wallets.GetAccountsAsync(profileId, Ct)).Single().Balance);
        Assert.Equal(open.Id, await topUps.FindByPaymentAsync("pi_1", Ct));
        Assert.Equal(bought with { Version = 1 }, await topUps.GetAsync(open.Id, Ct));
        Assert.Equal(1, await topUps.CountStartedAsync(profileId, Now, Ct));
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task A_top_up_change_that_would_overdraw_the_wallet_stores_nothing()
    {
        WalletRepository wallets = this.CreateRepository();
        TopUpRepository topUps = new(this.factory!);
        Guid profileId = Guid.CreateVersion7();
        Account paid = await wallets.GetOrOpenAccountAsync(profileId, AccountKind.CustomerPaid, Ct);
        TopUp open = new() { Id = Guid.CreateVersion7(), CustomerProfileId = profileId, Goins = 100, CreatedAt = Now };
        await topUps.AddAsync(open, Ct);
        await topUps.SaveAsync(open.Pay("pi_2", Now), [LedgerTransaction.TopUp(open.Id, 100, paid, Now)], Ct);
        TopUp bought = (await topUps.GetAsync(open.Id, Ct))!;

        // Believes 200 Goins are there.
        TopUpWriteOutcome outcome = await topUps.SaveAsync(
            bought.WithReturned(10_000) with { Recovered = 100 },
            [LedgerTransaction.TopUpReturn(open.Id, 1, 200, paid, Now)],
            Ct);

        Assert.Equal(TopUpWriteOutcome.Changed, outcome);
        Assert.Equal(bought, await topUps.GetAsync(open.Id, Ct));

        await topUps.SaveAsync(bought.WithReturned(10_000), [], Ct);
        Assert.Equal(100, Assert.Single(await topUps.GetWithDebtAsync(profileId, Ct)).Debt);
        Assert.Empty(await topUps.GetWithDebtAsync(Guid.CreateVersion7(), Ct));
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task Unfinished_top_ups_wait_for_their_turn()
    {
        this.CreateRepository();
        TopUpRepository topUps = new(this.factory!);
        TopUp old = new() { Id = Guid.CreateVersion7(), CustomerProfileId = Guid.CreateVersion7(), Goins = 100, CreatedAt = Now.AddHours(-1) };
        TopUp looked = old with { Id = Guid.CreateVersion7(), CheckedAt = Now };
        TopUp expired = old with { Id = Guid.CreateVersion7(), Status = TopUpStatus.Expired };
        foreach (TopUp topUp in new[] { old, looked, expired })
        {
            await topUps.AddAsync(topUp, Ct);
        }

        Assert.Equal([old], await topUps.GetUnfinishedAsync(Now.AddMinutes(-5), 10, Ct));
    }

    [Fact]
    public async Task Open_top_ups_of_a_customer_are_summed()
    {
        this.CreateRepository();
        TopUpRepository topUps = new(this.factory!);
        Guid me = Guid.CreateVersion7();
        TopUp first = new() { Id = Guid.CreateVersion7(), CustomerProfileId = me, Goins = 100, CreatedAt = Now };
        TopUp second = first with { Id = Guid.CreateVersion7(), Goins = 250 };
        TopUp expired = first with { Id = Guid.CreateVersion7(), Status = TopUpStatus.Expired };
        TopUp foreign = first with { Id = Guid.CreateVersion7(), CustomerProfileId = Guid.CreateVersion7() };
        foreach (TopUp topUp in new[] { first, second, expired, foreign })
        {
            await topUps.AddAsync(topUp, Ct);
        }

        Assert.Equal(350, await topUps.GetOpenTotalAsync(me, Ct));
        Assert.Equal(0, await topUps.GetOpenTotalAsync(Guid.CreateVersion7(), Ct));
    }

    private static BonusGrant NewGrant(Guid profileId, long amount)
    {
        return BonusGrant.Create(profileId, new Goin(amount), "Bonus za registraci", Now, BonusGrant.DefaultLifetime);
    }

    private WalletRepository CreateRepository()
    {
        Assert.SkipWhen(this.factory is null, $"Set {ConnectionVariable} to run the PostgreSQL wallet tests.");
        return new WalletRepository(this.factory!, TimeProvider.System);
    }

    /// <summary>
    ///     Every stored balance equals the sum of its entries, and every bonus account equals its grants' remaining sum.
    /// </summary>
    private async Task AssertLedgerConsistentAsync()
    {
        await using WalletsContext context = this.factory!.CreateDbContext();

        var balances = await context.Accounts
            .Select(a => new
            {
                a.Id,
                a.Kind,
                a.OwnerProfileId,
                a.Balance,
                Sum = context.Entries.Where(e => e.AccountId == a.Id).Sum(e => (long?)e.Amount) ?? 0,
                Grants = context.BonusGrants.Where(g => g.CustomerProfileId == a.OwnerProfileId).Sum(g => (long?)g.Remaining) ?? 0,
            })
            .ToListAsync(Ct);

        Assert.All(balances, b => Assert.Equal(b.Sum, b.Balance));
        Assert.All(balances.Where(b => b.Kind == AccountKind.CustomerBonus), b => Assert.Equal(b.Grants, b.Balance));
    }

    private sealed class TestContextFactory : IDbContextFactory<WalletsContext>
    {
        private readonly DbContextOptions<WalletsContext> options;

        public TestContextFactory(string connection)
        {
            this.options = new DbContextOptionsBuilder<WalletsContext>()
                .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "wallets"))
                .Options;
        }

        public WalletsContext CreateDbContext()
        {
            return new WalletsContext(this.options);
        }
    }
}
