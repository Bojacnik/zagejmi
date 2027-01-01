using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

using Zagejmi.Application.Wallets.TopUps;
using Zagejmi.Domain.Wallets;
using Zagejmi.Infrastructure.Wallets.Ctx;
using Zagejmi.Infrastructure.Wallets.Records;

namespace Zagejmi.Infrastructure.Wallets.Repositories;

/// <summary>
///     PostgreSQL implementation of <see cref="ITopUpRepository" />.
/// </summary>
public sealed class TopUpRepository : ITopUpRepository
{
    private readonly IDbContextFactory<WalletsContext> contextFactory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="TopUpRepository" /> class.
    /// </summary>
    /// <param name="contextFactory">Creates short-lived contexts.</param>
    public TopUpRepository(IDbContextFactory<WalletsContext> contextFactory)
    {
        this.contextFactory = contextFactory;
    }

    /// <inheritdoc />
    public async Task AddAsync(TopUp topUp, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(topUp);
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        context.TopUps.Add(ToRecord(topUp));
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<TopUp?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        TopUpRecord? record = await context.TopUps.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, cancellationToken);
        return record is null ? null : ToDomain(record);
    }

    /// <inheritdoc />
    public async Task<Guid?> FindByPaymentAsync(string paymentId, CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.TopUps
            .Where(t => t.PaymentId == paymentId)
            .Select(t => (Guid?)t.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<TopUpWriteOutcome> SaveAsync(
        TopUp topUp,
        IReadOnlyList<LedgerTransaction> money,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(topUp);
        ArgumentNullException.ThrowIfNull(money);
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        TopUpRecord record = ToRecord(topUp);
        record.Version = topUp.Version + 1;
        context.TopUps.Attach(record);
        context.Entry(record).State = EntityState.Modified;
        context.Entry(record).Property(r => r.Version).OriginalValue = topUp.Version;

        // Before the ledger: this locks the row, so whoever comes second sees the new version instead of a duplicate key.
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return TopUpWriteOutcome.Changed;
        }

        context.Transactions.AddRange(money.Select(WalletRepository.ToRecord));
        await context.SaveChangesAsync(cancellationToken);
        foreach (LedgerTransaction move in money)
        {
            if (!await WalletRepository.ApplyBalancesAsync(context, move, cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                return TopUpWriteOutcome.Changed;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return TopUpWriteOutcome.Saved;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TopUp>> GetUnfinishedAsync(
        DateTimeOffset before,
        int take,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        List<TopUpRecord> records = await context.TopUps
            .AsNoTracking()
            .Where(t => t.Status == TopUpStatus.Open && (t.CheckedAt ?? t.CreatedAt) < before)
            .OrderBy(t => t.CheckedAt ?? t.CreatedAt)
            .ThenBy(t => t.Id)
            .Take(take)
            .ToListAsync(cancellationToken);
        return [.. records.Select(ToDomain)];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TopUp>> GetWithDebtAsync(
        Guid? customerProfileId,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        List<TopUpRecord> records = await context.TopUps
            .AsNoTracking()
            .Where(t => t.Returned > t.Recovered && (customerProfileId == null || t.CustomerProfileId == customerProfileId))
            .OrderBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .ToListAsync(cancellationToken);
        return [.. records.Select(ToDomain)];
    }

    /// <inheritdoc />
    public async Task<int> CountStartedAsync(
        Guid customerProfileId,
        DateTimeOffset since,
        CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.TopUps.CountAsync(
            t => t.CustomerProfileId == customerProfileId && t.CreatedAt >= since,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<long> GetOpenTotalAsync(Guid customerProfileId, CancellationToken cancellationToken = default)
    {
        await using WalletsContext context = await this.contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.TopUps
            .Where(t => t.CustomerProfileId == customerProfileId && t.Status == TopUpStatus.Open)
            .SumAsync(t => t.Goins, cancellationToken);
    }

    private static TopUpRecord ToRecord(TopUp topUp) => new()
    {
        Id = topUp.Id,
        CustomerProfileId = topUp.CustomerProfileId,
        Goins = topUp.Goins,
        CreatedAt = topUp.CreatedAt,
        Status = topUp.Status,
        SessionId = topUp.SessionId,
        PaymentId = topUp.PaymentId,
        PaidAt = topUp.PaidAt,
        CheckedAt = topUp.CheckedAt,
        Returned = topUp.Returned,
        Recovered = topUp.Recovered,
        ReportedDebt = topUp.ReportedDebt,
        Version = topUp.Version,
    };

    private static TopUp ToDomain(TopUpRecord record) => new()
    {
        Id = record.Id,
        CustomerProfileId = record.CustomerProfileId,
        Goins = record.Goins,
        CreatedAt = record.CreatedAt,
        Status = record.Status,
        SessionId = record.SessionId,
        PaymentId = record.PaymentId,
        PaidAt = record.PaidAt,
        CheckedAt = record.CheckedAt,
        Returned = record.Returned,
        Recovered = record.Recovered,
        ReportedDebt = record.ReportedDebt,
        Version = record.Version,
    };
}
