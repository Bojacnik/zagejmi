using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

using Zagejmi.Domain.Auth;
using Zagejmi.Infrastructure.Auth.Users;
using Zagejmi.Infrastructure.Auth.Users.Ctx;
using Zagejmi.Infrastructure.Auth.Users.Records;
using Zagejmi.Infrastructure.Auth.Users.Repositories;

namespace Zagejmi.Infrastructure.Tests.Users;

/// <summary>
///     Runs account bans against a real PostgreSQL (set ZAGEJMI_TEST_POSTGRES, see the wallet tests); each run uses its
///     own throw-away database.
/// </summary>
public sealed class AccountBanRepositoryTests : IAsyncLifetime
{
    private const string ConnectionVariable = "ZAGEJMI_TEST_POSTGRES";

    private static readonly DateTimeOffset Start = new(2026, 11, 14, 12, 0, 0, TimeSpan.Zero);

    private static readonly EmailFingerprint Fingerprint = new("test-pepper");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string? serverConnection = Environment.GetEnvironmentVariable(ConnectionVariable);
    private readonly string databaseName = $"zagejmi_test_{Guid.NewGuid():N}";
    private TestContextFactory? factory;

    public async ValueTask InitializeAsync()
    {
        if (this.serverConnection is null)
        {
            return;
        }

        this.factory = new TestContextFactory(
            new NpgsqlConnectionStringBuilder(this.serverConnection) { Database = this.databaseName }.ConnectionString);
        await using ZagejmiUsersContext context = this.factory.CreateDbContext();
        await context.Database.MigrateAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (this.factory is null)
        {
            return;
        }

        await using ZagejmiUsersContext context = this.factory.CreateDbContext();
        await context.Database.EnsureDeletedAsync(Ct);
    }

    [Fact]
    public async Task Ban_removes_the_user_and_blocks_the_mailbox()
    {
        AccountBanRepository bans = this.CreateBans();
        Guid jana = await this.AddUserAsync("jana");
        Guid petr = await this.AddUserAsync("petr");

        AccountBan? stored = await bans.TryBanAsync(Ban(jana), "jana@gmail.com", Ct);

        Assert.Equal(Ban(jana) with { BlocksEmail = true }, stored);
        Assert.Equal(stored, await bans.GetAsync(jana, Ct));
        Assert.Null(await bans.GetAsync(petr, Ct));
        Assert.True(await bans.IsEmailBannedAsync("jana@gmail.com", Ct));
        Assert.False(await bans.IsEmailBannedAsync("petr@gmail.com", Ct));
        await using ZagejmiUsersContext context = this.factory!.CreateDbContext();
        Assert.Equal(petr, (await context.Users.SingleAsync(Ct)).Id);
        AccountBanRecord row = await context.AccountBans.SingleAsync(Ct);
        Assert.DoesNotContain("@", row.EmailFingerprint, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Ban_of_a_deleted_account_takes_the_mailbox_from_the_claim(bool readable)
    {
        AccountBanRepository bans = this.CreateBans();
        Guid jana = Guid.CreateVersion7();
        await using (ZagejmiUsersContext context = this.factory!.CreateDbContext())
        {
            context.SignUpBonusClaims.Add(new SignUpBonusClaimRecord
            {
                CanonicalEmail = readable ? "jana@gmail.com" : Fingerprint.Of("jana@gmail.com"),
                UserId = jana,
                ClaimedAt = Start,
            });
            await context.SaveChangesAsync(Ct);
        }

        Assert.True(await bans.CanBlockDeletedAsync(jana, Ct));
        Assert.True((await bans.TryBanAsync(Ban(jana), null, Ct))!.BlocksEmail);
        Assert.True(await bans.IsEmailBannedAsync("jana@gmail.com", Ct));

        Guid unknown = Guid.CreateVersion7();
        Assert.False(await bans.CanBlockDeletedAsync(unknown, Ct));
        Assert.False((await bans.TryBanAsync(Ban(unknown), null, Ct))!.BlocksEmail);
    }

    [Fact]
    public async Task Second_ban_changes_nothing()
    {
        AccountBanRepository bans = this.CreateBans();
        Guid jana = await this.AddUserAsync("jana");

        AccountBan?[] results = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(i => bans.TryBanAsync(Ban(jana) with { Reason = $"Důvod {i}" }, "jana@gmail.com", Ct)));

        AccountBan winner = Assert.Single(results.OfType<AccountBan>());
        Assert.Equal(winner.Reason, (await bans.GetAsync(jana, Ct))!.Reason);
    }

    [Fact]
    public async Task Unfinished_bans_are_listed_until_finished()
    {
        AccountBanRepository bans = this.CreateBans();
        Guid first = Guid.CreateVersion7();
        Guid second = Guid.CreateVersion7();
        await bans.TryBanAsync(Ban(second) with { BannedAt = Start.AddHours(1) }, null, Ct);
        await bans.TryBanAsync(Ban(first), null, Ct);

        Assert.Equal([first, second], await bans.GetUnfinishedAsync(10, Ct));
        Assert.Equal([first], await bans.GetUnfinishedAsync(1, Ct));

        await bans.FinishAsync(first, Start.AddHours(2), Ct);
        Assert.Equal([second], await bans.GetUnfinishedAsync(10, Ct));
    }

    private static AccountBan Ban(Guid userId) => new(userId, Guid.Empty, "Podvod", Start, false);

    private AccountBanRepository CreateBans()
    {
        Assert.SkipWhen(this.factory is null, $"Set {ConnectionVariable} to run the PostgreSQL ban tests.");
        return new AccountBanRepository(this.factory!, Fingerprint);
    }

    private async Task<Guid> AddUserAsync(string userName)
    {
        await using ZagejmiUsersContext context = this.factory!.CreateDbContext();
        UserRecord record = new()
        {
            Id = Guid.CreateVersion7(),
            UserName = userName,
            Email = $"{userName}@gmail.com",
            PasswordHash = "hash",
            PendingEmailVerificationTokenHash = null,
        };
        context.Users.Add(record);
        await context.SaveChangesAsync(Ct);
        return record.Id;
    }

    private sealed class TestContextFactory(string connection) : IDbContextFactory<ZagejmiUsersContext>
    {
        private readonly DbContextOptions<ZagejmiUsersContext> options = new DbContextOptionsBuilder<ZagejmiUsersContext>()
            .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "users"))
            .Options;

        public ZagejmiUsersContext CreateDbContext() => new(this.options);
    }
}
