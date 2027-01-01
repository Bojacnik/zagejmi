using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

using Xunit;

using Zagejmi.Domain.Auth;
using Zagejmi.Infrastructure.Auth.Users.Ctx;
using Zagejmi.Infrastructure.Auth.Users.Records;
using Zagejmi.Infrastructure.Auth.Users.Repositories;

namespace Zagejmi.Infrastructure.Tests.Users;

/// <summary>
///     Runs the user lookups, the case-insensitive unique indexes and the sign-up bonus claims against a real PostgreSQL
///     (set ZAGEJMI_TEST_POSTGRES, see the wallet tests); each run uses its own throw-away database.
/// </summary>
public sealed class UserRepositoryTests : IAsyncLifetime
{
    private const string ConnectionVariable = "ZAGEJMI_TEST_POSTGRES";

    /// <summary>
    ///     The last users migration before the case-insensitive indexes and the bonus claims.
    /// </summary>
    private const string MigrationBeforeIdentityRules = "20261113083422_MarkExistingUsersVerified";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string? serverConnection = Environment.GetEnvironmentVariable(ConnectionVariable);
    private readonly string databaseName = $"zagejmi_test_{Guid.NewGuid():N}";
    private TestContextFactory? factory;

    public ValueTask InitializeAsync()
    {
        if (this.serverConnection is not null)
        {
            string connection = new NpgsqlConnectionStringBuilder(this.serverConnection) { Database = this.databaseName }
                .ConnectionString;
            this.factory = new TestContextFactory(connection);
        }

        return ValueTask.CompletedTask;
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
    public async Task Email_login_finds_the_email_owner_even_when_a_legacy_user_has_that_email_as_user_name()
    {
        UserRepository repository = await this.CreateRepositoryAsync();
        Guid victim = await this.InsertAsync("obet", "Obet@Example.cz");
        await this.InsertAsync("obet@example.cz", "utocnik@example.cz");

        // Any update moves the victim's row behind the attacker's in the heap, which used to flip the result.
        await using (ZagejmiUsersContext context = this.factory!.CreateDbContext())
        {
            await context.Users.Where(u => u.Id == victim)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.IsGhostMode, true), Ct);
        }

        User? byEmail = await repository.GetByUserNameOrEmailAsync("obet@example.cz", Ct);
        User? byUserName = await repository.GetByUserNameOrEmailAsync("OBET", Ct);

        Assert.Equal(victim, byEmail?.Id);
        Assert.Equal(victim, byUserName?.Id);
    }

    [Fact]
    public async Task A_user_name_with_an_at_sign_is_not_found_by_user_name_lookup()
    {
        UserRepository repository = await this.CreateRepositoryAsync();
        await this.InsertAsync("legacy@name.cz", "owner@example.cz");

        Assert.Null(await repository.GetByUserNameOrEmailAsync("legacy@name.cz", Ct));
    }

    [Fact]
    public async Task User_exists_until_removed()
    {
        UserRepository repository = await this.CreateRepositoryAsync();
        Guid id = await this.InsertAsync("jana", "jana@example.cz");

        Assert.True(await repository.ExistsAsync(id, Ct));
        await repository.RemoveAsync(id, Ct);
        Assert.False(await repository.ExistsAsync(id, Ct));
    }

    [Fact]
    public async Task User_name_and_email_are_checked_against_each_other()
    {
        UserRepository repository = await this.CreateRepositoryAsync();
        await this.InsertAsync("obet@example.cz", "utocnik@example.cz");
        await this.InsertAsync("pepa", "pepa@example.cz");

        // A new e-mail that some legacy user has as user name.
        Assert.True(await repository.IsUserNameOrEmailTakenAsync("nekdo", "OBET@example.cz", Ct));

        // A user name that equals someone's e-mail (only possible for legacy input, kept as defense in depth).
        Assert.True(await repository.IsUserNameOrEmailTakenAsync("Pepa@Example.cz", "jiny@example.cz", Ct));

        Assert.True(await repository.IsUserNameOrEmailTakenAsync("PEPA", "jiny@example.cz", Ct));
        Assert.False(await repository.IsUserNameOrEmailTakenAsync("nekdo", "jiny@example.cz", Ct));
    }

    [Fact]
    public async Task User_names_and_emails_differing_only_in_case_cannot_both_be_stored()
    {
        UserRepository repository = await this.CreateRepositoryAsync();
        await repository.AddAsync(NewUser("Jana", "jana@example.cz"), Ct);

        await Assert.ThrowsAsync<DbUpdateException>(
            () => repository.AddAsync(NewUser("jana", "jina@example.cz"), Ct));
        await Assert.ThrowsAsync<DbUpdateException>(
            () => repository.AddAsync(NewUser("jina", "JANA@example.cz"), Ct));
    }

    [Fact]
    public async Task The_sign_up_bonus_is_claimed_once_per_canonical_email()
    {
        UserRepository repository = await this.CreateRepositoryAsync();
        Guid first = Guid.CreateVersion7();
        Guid second = Guid.CreateVersion7();

        Assert.True(await repository.TryClaimSignUpBonusAsync(first, "ja@gmail.com", Ct));
        Assert.True(await repository.TryClaimSignUpBonusAsync(first, "ja@gmail.com", Ct));
        Assert.False(await repository.TryClaimSignUpBonusAsync(second, "ja@gmail.com", Ct));
        Assert.True(await repository.TryClaimSignUpBonusAsync(second, "jiny@gmail.com", Ct));
    }

    [Fact]
    public async Task Migration_backfills_bonus_claims_for_verified_users_by_canonical_email()
    {
        await this.MigrateToAsync(MigrationBeforeIdentityRules);
        Guid earlier = await this.InsertRawAsync("ja", "J.A+one@GoogleMail.com", verifiedAt: "2026-11-01");
        await this.InsertRawAsync("ja2", "ja+two@gmail.com", verifiedAt: "2026-11-02");
        await this.InsertRawAsync("ja3", "ja+three@gmail.com", verifiedAt: null);

        UserRepository repository = await this.CreateRepositoryAsync();

        Assert.True(await repository.TryClaimSignUpBonusAsync(earlier, "ja@gmail.com", Ct));
        Assert.False(await repository.TryClaimSignUpBonusAsync(Guid.CreateVersion7(), "ja@gmail.com", Ct));
    }

    [Fact]
    public async Task Migration_stops_with_a_clear_message_when_case_insensitive_duplicates_exist()
    {
        await this.MigrateToAsync(MigrationBeforeIdentityRules);
        await this.InsertRawAsync("Jana", "jana@example.cz", verifiedAt: null);
        await this.InsertRawAsync("jana", "jina@example.cz", verifiedAt: null);

        await using ZagejmiUsersContext context = this.factory!.CreateDbContext();
        PostgresException error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.MigrateAsync(Ct));

        Assert.Contains("case-insensitive duplicate", error.MessageText, StringComparison.Ordinal);
    }

    private static User NewUser(string userName, string email)
    {
        return new User(Guid.CreateVersion7())
        {
            AuthCredentials = new AuthCredentials(userName, "hash", email),
        };
    }

    private async Task<UserRepository> CreateRepositoryAsync()
    {
        Assert.SkipWhen(this.factory is null, $"Set {ConnectionVariable} to run the PostgreSQL user tests.");
        await using ZagejmiUsersContext context = this.factory!.CreateDbContext();
        await context.Database.MigrateAsync(Ct);
        return new UserRepository(this.factory);
    }

    private async Task MigrateToAsync(string migration)
    {
        Assert.SkipWhen(this.factory is null, $"Set {ConnectionVariable} to run the PostgreSQL user tests.");
        await using ZagejmiUsersContext context = this.factory!.CreateDbContext();
        await context.GetService<IMigrator>().MigrateAsync(migration, Ct);
    }

    /// <summary>
    ///     Stores a row directly, as data created before the current registration rules could look.
    /// </summary>
    private async Task<Guid> InsertAsync(string userName, string email)
    {
        await using ZagejmiUsersContext context = this.factory!.CreateDbContext();
        UserRecord record = new()
        {
            Id = Guid.CreateVersion7(),
            UserName = userName,
            Email = email,
            PasswordHash = "hash",
            PendingEmailVerificationTokenHash = null,
        };
        context.Users.Add(record);
        await context.SaveChangesAsync(Ct);
        return record.Id;
    }

    /// <summary>
    ///     Inserts with plain SQL, for a schema older than the current model.
    /// </summary>
    private async Task<Guid> InsertRawAsync(string userName, string email, string? verifiedAt)
    {
        Guid id = Guid.CreateVersion7();
        await using ZagejmiUsersContext context = this.factory!.CreateDbContext();
        DateTimeOffset? verified = verifiedAt is null
            ? null
            : DateTimeOffset.Parse(verifiedAt + "T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO users."Users" ("Id", "UserName", "Email", "PasswordHash", "EmailVerifiedAt", "Gender", "GrammaticalGender", "IsGhostMode", "DefaultProfile")
             VALUES ({id}, {userName}, {email}, 'hash', {verified}, 'Unknown', 'Masculine', false, 'Customer')
             """,
            Ct);
        return id;
    }

    private sealed class TestContextFactory : IDbContextFactory<ZagejmiUsersContext>
    {
        private readonly DbContextOptions<ZagejmiUsersContext> options;

        public TestContextFactory(string connection)
        {
            this.options = new DbContextOptionsBuilder<ZagejmiUsersContext>()
                .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "users"))
                .Options;
        }

        public ZagejmiUsersContext CreateDbContext()
        {
            return new ZagejmiUsersContext(this.options);
        }
    }
}
