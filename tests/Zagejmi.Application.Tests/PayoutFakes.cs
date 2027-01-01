using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Tests;

/// <summary>
///     In-memory payouts with the same checks as the PostgreSQL repository.
/// </summary>
internal sealed class FakePayoutRepository(FakeWalletRepository wallets) : IPayoutRepository
{
    public Dictionary<Guid, Payout> Stored { get; } = [];

    /// <summary>Gets or sets what runs once right before the next save, to act like someone faster.</summary>
    public Func<Task>? BeforeSave { get; set; }

    /// <summary>Gets or sets what runs once right before the next new payout is stored.</summary>
    public Func<Task>? BeforeAdd { get; set; }

    public async Task<PayoutWriteOutcome> AddAsync(Payout payout, LedgerTransaction money, CancellationToken cancellationToken = default)
    {
        if (this.BeforeAdd is { } faster)
        {
            this.BeforeAdd = null;
            await faster();
        }

        if (this.Stored.Values.Any(p => p.PlayerProfileId == payout.PlayerProfileId && p.IsOpen))
        {
            return PayoutWriteOutcome.AlreadyOpen;
        }

        if (await wallets.PostAsync(money, null, cancellationToken) != PostOutcome.Posted)
        {
            return PayoutWriteOutcome.InsufficientFunds;
        }

        this.Stored.Add(payout.Id, payout with { Number = this.Stored.Count + 1 });
        return PayoutWriteOutcome.Saved;
    }

    public async Task<PayoutWriteOutcome> SaveAsync(Payout payout, LedgerTransaction? money, CancellationToken cancellationToken = default)
    {
        if (this.BeforeSave is { } faster)
        {
            this.BeforeSave = null;
            await faster();
        }

        if (this.Stored[payout.Id].Version != payout.Version)
        {
            return PayoutWriteOutcome.Changed;
        }

        if (money is not null && await wallets.PostAsync(money, null, cancellationToken) != PostOutcome.Posted)
        {
            throw new InvalidOperationException("The Goins could not be returned.");
        }

        this.Stored[payout.Id] = payout with { Version = payout.Version + 1 };
        return PayoutWriteOutcome.Saved;
    }

    public Task<Payout?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Stored.GetValueOrDefault(id));

    public Task<IReadOnlyList<Payout>> GetForPlayerAsync(Guid playerProfileId, int take, CancellationToken cancellationToken = default) =>
        List(this.Stored.Values.Where(p => p.PlayerProfileId == playerProfileId).OrderByDescending(p => p.CreatedAt).Take(take));

    public Task<IReadOnlyList<Payout>> GetOpenAsync(CancellationToken cancellationToken = default) =>
        List(this.Stored.Values.Where(p => p.IsOpen).OrderBy(p => p.CreatedAt));

    public Task<IReadOnlyList<Payout>> GetToNotifyAsync(
        DateTimeOffset now,
        int take,
        CancellationToken cancellationToken = default) =>
        List(this.Stored.Values
            .Where(p => p.Status is PayoutStatus.Requested or PayoutStatus.Paid or PayoutStatus.Rejected
                        && p.NotifiedStatus != p.Status
                        && (p.NotifyAfter is null || p.NotifyAfter <= now))
            .OrderBy(p => p.CreatedAt)
            .Take(take));

    public Task<long> GetPaidTotalAsync(Guid playerProfileId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Stored.Values
            .Where(p => p.PlayerProfileId == playerProfileId && p.Status == PayoutStatus.Paid)
            .Sum(p => p.Goins));

    public Task<IReadOnlyList<PlayerEarning>> GetEarningsAsync(Guid playerProfileId, CancellationToken cancellationToken = default)
    {
        Guid? account = wallets.Accounts
            .SingleOrDefault(a => a.OwnerProfileId == playerProfileId && a.Kind == AccountKind.PlayerEarnings)?.Id;
        return Task.FromResult<IReadOnlyList<PlayerEarning>>(
        [
            .. wallets.Posted
                .Where(t => t.Type == LedgerTransactionType.OrderPayout && t.Entries.Any(e => e.AccountId == account))
                .OrderBy(t => t.CreatedAt)
                .Select(t => new PlayerEarning(
                    t.CreatedAt,
                    t.Entries.Where(e => e.AccountId == account).Sum(e => e.Amount),
                    -t.Entries.Where(e => e.AccountKind == AccountKind.PromoBudget && e.Funding == Funding.Paid).Sum(e => e.Amount))),
        ]);
    }

    private static Task<IReadOnlyList<Payout>> List(IEnumerable<Payout> payouts) =>
        Task.FromResult<IReadOnlyList<Payout>>([.. payouts]);
}

/// <summary>
///     Stands in for the encryption: the stored text does not contain the number.
/// </summary>
internal sealed class FakePayoutAccountProtector : IPayoutAccountProtector
{
    private readonly Dictionary<string, PayoutAccount> known = [];

    public string Protect(PayoutAccount account)
    {
        string key = $"encrypted-{this.known.Count}";
        this.known.Add(key, account);
        return key;
    }

    public PayoutAccount? Unprotect(string protectedAccount) => this.known.GetValueOrDefault(protectedAccount);

    public void LoseKeys() => this.known.Clear();
}
