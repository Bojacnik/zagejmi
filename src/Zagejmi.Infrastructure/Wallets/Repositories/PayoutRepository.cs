using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Npgsql;

using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Domain.Wallets;
using Zagejmi.Infrastructure.Wallets.Ctx;
using Zagejmi.Infrastructure.Wallets.Records;

namespace Zagejmi.Infrastructure.Wallets.Repositories;

/// <summary>
///     PostgreSQL implementation of <see cref="IPayoutRepository" />.
/// </summary>
public sealed class PayoutRepository : IPayoutRepository
{
    private readonly IDbContextFactory<WalletsContext> contextFactory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PayoutRepository" /> class.
    /// </summary>
    /// <param name="contextFactory">Creates short-lived contexts.</param>
    public PayoutRepository(IDbContextFactory<WalletsContext> contextFactory)
    {
        this.contextFactory = contextFactory;
    }

    /// <inheritdoc />
    public async Task<PayoutWriteOutcome> AddAsync(
        Payout payout,
        LedgerTransaction money,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payout);
        ArgumentNullException.ThrowIfNull(money);
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        context.Payouts.Add(ToRecord(payout));
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (
            ex.InnerException is PostgresException { ConstraintName: WalletsContext.OpenPayoutIndex })
        {
            await transaction.RollbackAsync(cancellationToken);
            return PayoutWriteOutcome.AlreadyOpen;
        }

        return await PostAndCommitAsync(context, transaction, money, cancellationToken)
            ? PayoutWriteOutcome.Saved
            : PayoutWriteOutcome.InsufficientFunds;
    }

    /// <inheritdoc />
    public async Task<PayoutWriteOutcome> SaveAsync(
        Payout payout,
        LedgerTransaction? money,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payout);
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        PayoutRecord record = ToRecord(payout);
        record.Version = payout.Version + 1;
        context.Payouts.Attach(record);
        context.Entry(record).State = EntityState.Modified;
        context.Entry(record).Property(r => r.Number).IsModified = false;
        context.Entry(record).Property(r => r.Version).OriginalValue = payout.Version;

        // Before the ledger: this locks the row, so whoever comes second sees the new version instead of a duplicate key.
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return PayoutWriteOutcome.Changed;
        }

        return await PostAndCommitAsync(context, transaction, money, cancellationToken)
            ? PayoutWriteOutcome.Saved
            : throw new InvalidOperationException($"The Goins of payout {payout.Id} could not be returned.");
    }

    /// <inheritdoc />
    public async Task<Payout?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        PayoutRecord? record = await context.Payouts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        return record is null ? null : ToDomain(record);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Payout>> GetForPlayerAsync(
        Guid playerProfileId,
        int take,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await ListAsync(
            context.Payouts
                .Where(p => p.PlayerProfileId == playerProfileId)
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.Id)
                .Take(take),
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Payout>> GetOpenAsync(CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await ListAsync(
            context.Payouts
                .Where(p => p.Status == PayoutStatus.Requested || p.Status == PayoutStatus.Sending)
                .OrderBy(p => p.CreatedAt)
                .ThenBy(p => p.Id),
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Payout>> GetToNotifyAsync(
        DateTimeOffset now,
        int take,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await ListAsync(
            context.Payouts
                .Where(p => (p.Status == PayoutStatus.Requested
                             || p.Status == PayoutStatus.Paid
                             || p.Status == PayoutStatus.Rejected)
                            && p.NotifiedStatus != p.Status
                            && (p.NotifyAfter == null || p.NotifyAfter <= now))
                .OrderBy(p => p.CreatedAt)
                .ThenBy(p => p.Id)
                .Take(take),
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<long> GetPaidTotalAsync(Guid playerProfileId, CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.Payouts
            .Where(p => p.PlayerProfileId == playerProfileId && p.Status == PayoutStatus.Paid)
            .SumAsync(p => p.Goins, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PlayerEarning>> GetEarningsAsync(
        Guid playerProfileId,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        Guid accountId = await context.Accounts
            .Where(a => a.OwnerProfileId == playerProfileId && a.Kind == AccountKind.PlayerEarnings)
            .Select(a => a.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (accountId == Guid.Empty)
        {
            return [];
        }

        // The promo budget pays the player's share of bonus Goins in paid ones (see LedgerTransaction.OrderPayout).
        var rows = await context.Transactions
            .Where(t => t.Type == LedgerTransactionType.OrderPayout && t.Entries.Any(e => e.AccountId == accountId))
            .OrderBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .Select(t => new
            {
                t.CreatedAt,
                Goins = t.Entries.Where(e => e.AccountId == accountId).Sum(e => e.Amount),
                FromPromo = t.Entries
                    .Where(e => e.AccountKind == AccountKind.PromoBudget && e.Funding == Funding.Paid)
                    .Sum(e => e.Amount),
            })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new PlayerEarning(r.CreatedAt, r.Goins, -r.FromPromo))];
    }

    private static async Task<bool> PostAndCommitAsync(
        WalletsContext context,
        IDbContextTransaction transaction,
        LedgerTransaction? money,
        CancellationToken cancellationToken)
    {
        if (money is not null)
        {
            context.Transactions.Add(WalletRepository.ToRecord(money));
            await context.SaveChangesAsync(cancellationToken);
            if (!await WalletRepository.ApplyBalancesAsync(context, money, cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static async Task<IReadOnlyList<Payout>> ListAsync(IQueryable<PayoutRecord> query, CancellationToken cancellationToken)
    {
        List<PayoutRecord> records = await query.AsNoTracking().ToListAsync(cancellationToken);
        return [.. records.Select(ToDomain)];
    }

    private static PayoutRecord ToRecord(Payout payout) => new()
    {
        Id = payout.Id,
        PlayerProfileId = payout.PlayerProfileId,
        Goins = payout.Goins,
        FromBonus = payout.FromBonus,
        CreatedAt = payout.CreatedAt,
        ProtectedAccount = payout.ProtectedAccount,
        AccountEnding = payout.AccountEnding,
        Number = payout.Number,
        Status = payout.Status,
        RejectReason = payout.RejectReason,
        ClosedAt = payout.ClosedAt,
        HandledByUserId = payout.HandledByUserId,
        NotifiedStatus = payout.NotifiedStatus,
        NotifyFailures = payout.NotifyFailures,
        NotifyAfter = payout.NotifyAfter,
        Version = payout.Version,
    };

    private static Payout ToDomain(PayoutRecord record) => new()
    {
        Id = record.Id,
        PlayerProfileId = record.PlayerProfileId,
        Goins = record.Goins,
        FromBonus = record.FromBonus,
        CreatedAt = record.CreatedAt,
        ProtectedAccount = record.ProtectedAccount,
        AccountEnding = record.AccountEnding,
        Number = record.Number,
        Status = record.Status,
        RejectReason = record.RejectReason,
        ClosedAt = record.ClosedAt,
        HandledByUserId = record.HandledByUserId,
        NotifiedStatus = record.NotifiedStatus,
        NotifyFailures = record.NotifyFailures,
        NotifyAfter = record.NotifyAfter,
        Version = record.Version,
    };
}
