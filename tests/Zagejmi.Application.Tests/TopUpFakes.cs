using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Application.Wallets.TopUps;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Tests;

/// <summary>
///     In-memory top-ups with the same version check as the PostgreSQL repository.
/// </summary>
internal sealed class FakeTopUpRepository(FakeWalletRepository wallets) : ITopUpRepository
{
    public Dictionary<Guid, TopUp> Stored { get; } = [];

    /// <summary>Gets or sets what runs once right before the next save, to act like someone faster.</summary>
    public Func<Task>? BeforeSave { get; set; }

    public Task AddAsync(TopUp topUp, CancellationToken cancellationToken = default)
    {
        this.Stored.Add(topUp.Id, topUp);
        return Task.CompletedTask;
    }

    public Task<TopUp?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Stored.GetValueOrDefault(id));

    public Task<Guid?> FindByPaymentAsync(string paymentId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Stored.Values.FirstOrDefault(t => t.PaymentId == paymentId)?.Id);

    public async Task<TopUpWriteOutcome> SaveAsync(
        TopUp topUp,
        IReadOnlyList<LedgerTransaction> money,
        CancellationToken cancellationToken = default)
    {
        if (this.BeforeSave is { } faster)
        {
            this.BeforeSave = null;
            await faster();
        }

        if (this.Stored[topUp.Id].Version != topUp.Version)
        {
            return TopUpWriteOutcome.Changed;
        }

        foreach (LedgerTransaction move in money)
        {
            if (await wallets.PostAsync(move, null, cancellationToken) != PostOutcome.Posted)
            {
                return TopUpWriteOutcome.Changed;
            }
        }

        this.Stored[topUp.Id] = topUp with { Version = topUp.Version + 1 };
        return TopUpWriteOutcome.Saved;
    }

    public Task<IReadOnlyList<TopUp>> GetUnfinishedAsync(DateTimeOffset before, int take, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TopUp>>(
        [
            .. this.Stored.Values
                .Where(t => t.Status == TopUpStatus.Open && (t.CheckedAt ?? t.CreatedAt) < before)
                .OrderBy(t => t.CheckedAt ?? t.CreatedAt)
                .Take(take),
        ]);

    public Task<IReadOnlyList<TopUp>> GetWithDebtAsync(Guid? customerProfileId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<TopUp>>(
            [.. this.Stored.Values.Where(t => t.Debt > 0 && (customerProfileId is null || t.CustomerProfileId == customerProfileId))]);

    public Task<long> GetOpenTotalAsync(Guid customerProfileId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Stored.Values
            .Where(t => t.CustomerProfileId == customerProfileId && t.Status == TopUpStatus.Open)
            .Sum(t => t.Goins));

    public Task<int> CountStartedAsync(Guid customerProfileId, DateTimeOffset since, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Stored.Values.Count(t => t.CustomerProfileId == customerProfileId && t.CreatedAt >= since));
}

internal sealed class FakePaymentGateway : IPaymentGateway
{
    public bool IsAvailable { get; set; } = true;

    public bool Fail { get; set; }

    public Dictionary<string, PaymentState> Payments { get; } = [];

    public List<(TopUp TopUp, string PaidUrl, string CancelledUrl)> Opened { get; } = [];

    public Task<PaymentPage> OpenAsync(TopUp topUp, string paidUrl, string cancelledUrl, CancellationToken cancellationToken = default)
    {
        this.ThrowIfFailing();
        this.Opened.Add((topUp, paidUrl, cancelledUrl));
        string session = $"cs_{topUp.Id}";
        this.Payments[session] = new PaymentState(TopUpStatus.Open, false, "czk", topUp.PriceHalere, null, 0);
        return Task.FromResult(new PaymentPage(session, new Uri($"https://pay.example.test/{session}")));
    }

    public Task<PaymentState> GetAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        this.ThrowIfFailing();
        return Task.FromResult(this.Payments[sessionId]);
    }

    public PaymentNotice? ReadNotice(string body, string? signature) => throw new NotSupportedException();

    private void ThrowIfFailing()
    {
        if (this.Fail)
        {
            throw new PaymentGatewayException("Down.");
        }
    }
}

internal sealed class FakeSiteLinks : ISiteLinks
{
    public string To(string path) => "https://zagejmi.example.test" + path;
}
