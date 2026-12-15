using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

using Zagejmi.Infrastructure.Auth.AccessTokens.Ctx;
using Zagejmi.Infrastructure.Auth.AccessTokens.Records;
using Zagejmi.Infrastructure.Auth.AccessTokens.Repositories;

namespace Zagejmi.Infrastructure.Tests.Auth;

/// <summary>
///     Runs the access-token revocation list against a real PostgreSQL (set ZAGEJMI_TEST_POSTGRES, see the wallet
///     tests); each run uses its own throw-away database.
/// </summary>
public sealed class AccessTokenRevocationsTests : IAsyncLifetime
{
    private const string ConnectionVariable = "ZAGEJMI_TEST_POSTGRES";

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

        string connection = new NpgsqlConnectionStringBuilder(this.serverConnection) { Database = this.databaseName }
            .ConnectionString;

        this.factory = new TestContextFactory(connection);
        await using AccessTokensContext context = this.factory.CreateDbContext();
        await context.Database.MigrateAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (this.factory is null)
        {
            return;
        }

        await using AccessTokensContext context = this.factory.CreateDbContext();
        await context.Database.EnsureDeletedAsync(Ct);
    }

    [Fact]
    public async Task A_revoked_token_is_reported_as_revoked_and_others_are_not()
    {
        AccessTokenRevocations revocations = this.Create();
        Guid userId = Guid.CreateVersion7();

        await revocations.RevokeAsync(userId, "jti-revoked", DateTimeOffset.UtcNow.AddMinutes(30), "logout", Ct);

        Assert.True(await revocations.IsRevokedAsync("jti-revoked", Ct));
        Assert.False(await revocations.IsRevokedAsync("jti-other", Ct));
    }

    [Fact]
    public async Task Revoking_the_same_token_twice_is_harmless()
    {
        AccessTokenRevocations revocations = this.Create();
        Guid userId = Guid.CreateVersion7();
        DateTimeOffset expiresAt = DateTimeOffset.UtcNow.AddMinutes(30);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(
            _ => revocations.RevokeAsync(userId, "jti-twice", expiresAt, "logout", Ct)));

        await using AccessTokensContext context = this.factory!.CreateDbContext();
        RevokedAccessTokenRecord stored = Assert.Single(await context.RevokedAccessTokens.ToListAsync(Ct));
        Assert.Equal(userId, stored.UserId);
        Assert.Equal("logout", stored.Reason);
        Assert.True(await revocations.IsRevokedAsync("jti-twice", Ct));
    }

    [Fact]
    public async Task Revoking_removes_entries_of_tokens_that_have_expired_anyway()
    {
        AccessTokenRevocations revocations = this.Create();
        Guid userId = Guid.CreateVersion7();

        await revocations.RevokeAsync(userId, "jti-old", DateTimeOffset.UtcNow.AddMinutes(-1), "logout", Ct);
        await revocations.RevokeAsync(userId, "jti-new", DateTimeOffset.UtcNow.AddMinutes(30), "logout", Ct);

        await using AccessTokensContext context = this.factory!.CreateDbContext();
        RevokedAccessTokenRecord remaining = Assert.Single(await context.RevokedAccessTokens.ToListAsync(Ct));
        Assert.Equal("jti-new", remaining.JwtId);
    }

    private AccessTokenRevocations Create()
    {
        Assert.SkipWhen(this.factory is null, $"Set {ConnectionVariable} to run the PostgreSQL revocation tests.");
        return new AccessTokenRevocations(this.factory!);
    }

    private sealed class TestContextFactory : IDbContextFactory<AccessTokensContext>
    {
        private readonly DbContextOptions<AccessTokensContext> options;

        public TestContextFactory(string connection)
        {
            this.options = new DbContextOptionsBuilder<AccessTokensContext>()
                .UseNpgsql(
                    connection,
                    npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "access_tokens"))
                .Options;
        }

        public AccessTokensContext CreateDbContext()
        {
            return new AccessTokensContext(this.options);
        }
    }
}
