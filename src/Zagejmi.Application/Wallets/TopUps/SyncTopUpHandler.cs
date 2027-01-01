using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Wallets.TopUps;

/// <summary>
///     Brings a top-up and the wallet in line with what the payment provider says. The provider's messages, the page the
///     customer returns to and the background job all end up here, in any order and any number of times.
/// </summary>
public sealed partial class SyncTopUpHandler
{
    /// <summary>
    ///     The only currency Goins are sold in.
    /// </summary>
    public const string Currency = "czk";

    private const int MaxAttempts = 5;

    // A payment page opens within seconds; a top-up that still has none was never offered to anybody.
    private static readonly TimeSpan OpeningTime = TimeSpan.FromHours(1);

    private readonly IProfileRepository profileRepository;
    private readonly IWalletRepository walletRepository;
    private readonly ITopUpRepository topUpRepository;
    private readonly IPaymentGateway gateway;
    private readonly TimeProvider clock;
    private readonly ILogger<SyncTopUpHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SyncTopUpHandler" /> class.
    /// </summary>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="walletRepository">The wallet repository.</param>
    /// <param name="topUpRepository">The top-up repository.</param>
    /// <param name="gateway">The payment provider.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="logger">The logger.</param>
    public SyncTopUpHandler(
        IProfileRepository profileRepository,
        IWalletRepository walletRepository,
        ITopUpRepository topUpRepository,
        IPaymentGateway gateway,
        TimeProvider clock,
        ILogger<SyncTopUpHandler> logger)
    {
        this.profileRepository = profileRepository;
        this.walletRepository = walletRepository;
        this.topUpRepository = topUpRepository;
        this.gateway = gateway;
        this.clock = clock;
        this.logger = logger;
    }

    /// <summary>
    ///     Handles a verified message from the provider. Messages about payments we do not know are ignored.
    /// </summary>
    /// <param name="notice">The message.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when everything is stored.</returns>
    public async Task HandleNoticeAsync(PaymentNotice notice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(notice);
        Guid? id = notice.TopUpId
                   ?? (notice.PaymentId is null
                       ? null
                       : await this.topUpRepository.FindByPaymentAsync(notice.PaymentId, cancellationToken));
        if (id is { } topUpId)
        {
            await this.Handle(topUpId, cancellationToken);
        }
    }

    /// <summary>
    ///     Looks up a top-up for the customer who started it.
    /// </summary>
    /// <param name="userId">The signed-in user.</param>
    /// <param name="topUpId">The top-up.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current top-up, or a failure when it is not theirs.</returns>
    public async Task<Result<TopUp>> HandleForUserAsync(Guid userId, Guid topUpId, CancellationToken cancellationToken = default)
    {
        CustomerProfile? customer = await this.profileRepository.GetCustomerByUserIdAsync(userId, cancellationToken);
        TopUp? topUp = await this.topUpRepository.GetAsync(topUpId, cancellationToken);
        if (customer is null || topUp is null || topUp.CustomerProfileId != customer.Id)
        {
            return Result<TopUp>.Failure(TopUpErrors.NotFound(topUpId));
        }

        if (topUp.Status != TopUpStatus.Open)
        {
            return topUp;
        }

        try
        {
            return await this.Handle(topUpId, cancellationToken) ?? topUp;
        }
        catch (PaymentGatewayException ex)
        {
            // The page asks again in a moment, and the background job later.
            this.LogLookupFailed(ex, topUpId);
            return topUp;
        }
    }

    /// <summary>
    ///     Looks the payment up and stores what changed.
    /// </summary>
    /// <param name="topUpId">The top-up.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The current top-up, or <see langword="null" /> when it does not exist.</returns>
    /// <exception cref="PaymentGatewayException">Thrown when the provider fails.</exception>
    public async Task<TopUp?> Handle(Guid topUpId, CancellationToken cancellationToken = default)
    {
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            // Read before asking the provider: if anyone stores a newer state meanwhile, the version has moved on.
            TopUp? topUp = await this.topUpRepository.GetAsync(topUpId, cancellationToken);
            if (topUp is null)
            {
                return null;
            }

            (TopUp next, List<LedgerTransaction> money) = await this.ApplyAsync(topUp, cancellationToken);
            if (next == topUp)
            {
                return topUp;
            }

            if (await this.topUpRepository.SaveAsync(next, money, cancellationToken) == TopUpWriteOutcome.Saved)
            {
                if (topUp.Status != TopUpStatus.Paid && next.Status == TopUpStatus.Paid)
                {
                    this.LogPaid(topUpId, next.Goins);
                    await this.CollectDebtsAsync(next.CustomerProfileId, cancellationToken);
                }

                return next;
            }
        }

        throw new InvalidOperationException($"Top-up {topUpId} kept changing.");
    }

    /// <summary>
    ///     Takes what customers owe for returned payments from the paid Goins they have now.
    /// </summary>
    /// <param name="customerProfileId">Only this customer, or <see langword="null" /> for everyone.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the debts are settled as far as possible.</returns>
    public async Task CollectDebtsAsync(Guid? customerProfileId, CancellationToken cancellationToken = default)
    {
        foreach (TopUp topUp in await this.topUpRepository.GetWithDebtAsync(customerProfileId, cancellationToken))
        {
            Account paid = await this.PaidAccountAsync(topUp, cancellationToken);
            (TopUp next, LedgerTransaction? move) = topUp.Settle(paid, paid.Balance, this.clock.GetUtcNow());
            if (move is not null)
            {
                // Losing against a concurrent change is fine, the next run continues.
                await this.topUpRepository.SaveAsync(next, [move], cancellationToken);
            }
        }
    }

    private async Task<(TopUp Next, List<LedgerTransaction> Money)> ApplyAsync(TopUp topUp, CancellationToken cancellationToken)
    {
        DateTimeOffset now = this.clock.GetUtcNow();
        if (topUp.SessionId is null)
        {
            bool abandoned = topUp.Status == TopUpStatus.Open && topUp.CreatedAt < now - OpeningTime;
            return (abandoned ? topUp with { Status = TopUpStatus.Expired } : topUp, []);
        }

        PaymentState state = await this.gateway.GetAsync(topUp.SessionId, cancellationToken);
        if (state.Status != TopUpStatus.Paid)
        {
            return topUp.Status == TopUpStatus.Open
                ? (topUp with { Status = state.Status, CheckedAt = now }, [])
                : (topUp, []);
        }

        if (state.IsLive || state.Currency != Currency || state.Amount != topUp.PriceHalere || state.PaymentId is null)
        {
            this.LogMismatch(topUp.Id, state.Amount, state.Currency, state.IsLive);
            return topUp.Status == TopUpStatus.Open ? (topUp with { CheckedAt = now }, []) : (topUp, []);
        }

        Account paid = await this.PaidAccountAsync(topUp, cancellationToken);
        long available = paid.Balance;
        TopUp next = topUp;
        List<LedgerTransaction> money = [];
        if (topUp.Status != TopUpStatus.Paid)
        {
            next = next.Pay(state.PaymentId, now) with { CheckedAt = now };
            money.Add(LedgerTransaction.TopUp(topUp.Id, topUp.Goins, paid, now));
            available += topUp.Goins;
        }

        (next, LedgerTransaction? move) = next.WithReturned(state.Returned).Settle(paid, available, now);
        if (move is not null)
        {
            money.Add(move);
        }

        return (next, money);
    }

    private Task<Account> PaidAccountAsync(TopUp topUp, CancellationToken cancellationToken) =>
        this.walletRepository.GetOrOpenAccountAsync(topUp.CustomerProfileId, AccountKind.CustomerPaid, cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "Top-up {TopUpId} was paid, {Goins} Goins credited.")]
    private partial void LogPaid(Guid topUpId, long goins);

    [LoggerMessage(Level = LogLevel.Error, Message = "The payment of top-up {TopUpId} does not match ({Amount} {Currency}, live: {IsLive}). Nothing was credited.")]
    private partial void LogMismatch(Guid topUpId, long amount, string currency, bool isLive);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The payment of top-up {TopUpId} could not be looked up.")]
    private partial void LogLookupFailed(Exception exception, Guid topUpId);
}
