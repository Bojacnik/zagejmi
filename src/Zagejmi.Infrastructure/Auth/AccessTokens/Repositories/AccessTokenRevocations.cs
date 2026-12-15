using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Zagejmi.Application.Auth.Tokens;
using Zagejmi.Infrastructure.Auth.AccessTokens.Ctx;

namespace Zagejmi.Infrastructure.Auth.AccessTokens.Repositories;

/// <summary>
///     EF Core implementation of <see cref="IAccessTokenRevocations" /> (the <c>RevokedAccessTokens</c> table).
/// </summary>
public class AccessTokenRevocations : IAccessTokenRevocations
{
    private readonly IDbContextFactory<AccessTokensContext> contextFactory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AccessTokenRevocations" /> class.
    /// </summary>
    /// <param name="contextFactory">Creates a short-lived database context per operation, so concurrent calls on one Blazor circuit never share a DbContext.</param>
    public AccessTokenRevocations(IDbContextFactory<AccessTokensContext> contextFactory)
    {
        this.contextFactory = contextFactory;
    }

    /// <inheritdoc />
    public async Task RevokeAsync(
        Guid userId,
        string jwtId,
        DateTimeOffset expiresAt,
        string reason,
        CancellationToken cancellationToken = default)
    {
        await using AccessTokensContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        // A double-clicked logout (or the API and the UI both signing out) must not fail on the unique jti index.
        await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO access_tokens."RevokedAccessTokens" ("Id", "UserId", "JwtId", "RevokedAt", "ExpiresAt", "Reason")
             VALUES ({Guid.CreateVersion7()}, {userId}, {jwtId}, {now}, {expiresAt}, {reason})
             ON CONFLICT ("JwtId") DO NOTHING
             """,
            cancellationToken);

        // Entries are only needed until their token would expire anyway; tidy up on the way (indexed by ExpiresAt).
        await context.RevokedAccessTokens
            .Where(x => x.ExpiresAt <= now)
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> IsRevokedAsync(string jwtId, CancellationToken cancellationToken = default)
    {
        await using AccessTokensContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.RevokedAccessTokens
            .AsNoTracking()
            .AnyAsync(x => x.JwtId == jwtId, cancellationToken);
    }
}
