using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Infrastructure.Auth.Users.Ctx;
using Zagejmi.Infrastructure.Auth.Users.Records;

namespace Zagejmi.Infrastructure.Auth.Users.Repositories;

/// <summary>
///     Implements <see cref="IAccountBanRepository" /> on the users database.
/// </summary>
public sealed class AccountBanRepository : IAccountBanRepository
{
    private readonly IDbContextFactory<ZagejmiUsersContext> contextFactory;
    private readonly IEmailFingerprint fingerprint;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AccountBanRepository" /> class.
    /// </summary>
    /// <param name="contextFactory">Factory for <see cref="ZagejmiUsersContext" /> instances.</param>
    /// <param name="fingerprint">Hides the mailboxes.</param>
    public AccountBanRepository(IDbContextFactory<ZagejmiUsersContext> contextFactory, IEmailFingerprint fingerprint)
    {
        this.contextFactory = contextFactory;
        this.fingerprint = fingerprint;
    }

    /// <inheritdoc />
    public async Task<AccountBan?> TryBanAsync(
        AccountBan ban,
        string? canonicalEmail,
        CancellationToken cancellationToken = default)
    {
        await using ZagejmiUsersContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        string? mailbox = canonicalEmail is null
            ? await this.FromClaimAsync(context, ban.UserId, cancellationToken)
            : this.fingerprint.Of(canonicalEmail);

        // ON CONFLICT makes the second of two admins wait for the first and then lose, instead of failing.
        int inserted = await context.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO users."AccountBans" ("UserId", "EmailFingerprint", "Reason", "BannedBy", "BannedAt")
             VALUES ({ban.UserId}, {mailbox}, {ban.Reason}, {ban.BannedBy}, {ban.BannedAt})
             ON CONFLICT ("UserId") DO NOTHING
             """,
            cancellationToken);
        if (inserted == 0)
        {
            return null;
        }

        await context.Users.Where(u => u.Id == ban.UserId).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ban with { BlocksEmail = mailbox is not null };
    }

    /// <inheritdoc />
    public async Task<AccountBan?> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using ZagejmiUsersContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.AccountBans
            .Where(b => b.UserId == userId)
            .Select(b => new AccountBan(b.UserId, b.BannedBy, b.Reason, b.BannedAt, b.EmailFingerprint != null))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> IsEmailBannedAsync(string canonicalEmail, CancellationToken cancellationToken = default)
    {
        string mailbox = this.fingerprint.Of(canonicalEmail);
        await using ZagejmiUsersContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.AccountBans.AnyAsync(b => b.EmailFingerprint == mailbox, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> CanBlockDeletedAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using ZagejmiUsersContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.SignUpBonusClaims.AnyAsync(c => c.UserId == userId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetUnfinishedAsync(int take, CancellationToken cancellationToken = default)
    {
        await using ZagejmiUsersContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.AccountBans
            .Where(b => b.FinishedAt == null)
            .OrderBy(b => b.BannedAt)
            .ThenBy(b => b.UserId)
            .Select(b => b.UserId)
            .Take(take)
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task FinishAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        await using ZagejmiUsersContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await context.AccountBans
            .Where(b => b.UserId == userId && b.FinishedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(b => b.FinishedAt, now), cancellationToken);
    }

    private async Task<string?> FromClaimAsync(ZagejmiUsersContext context, Guid userId, CancellationToken cancellationToken)
    {
        string? claimed = await context.SignUpBonusClaims
            .Where(c => c.UserId == userId)
            .Select(c => c.CanonicalEmail)
            .FirstOrDefaultAsync(cancellationToken);

        // Claims from older versions hold the address itself until the hourly job replaces it.
        return claimed is not null && claimed.Contains('@', StringComparison.Ordinal) ? this.fingerprint.Of(claimed) : claimed;
    }
}
