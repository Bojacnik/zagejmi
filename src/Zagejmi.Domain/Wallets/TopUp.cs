using System;
using System.Collections.Generic;

namespace Zagejmi.Domain.Wallets;

/// <summary>
///     One purchase of Goins with real money.
/// </summary>
public sealed record TopUp
{
    /// <summary>
    ///     The price of one Goin in haléře: 1 Goin = 1 CZK.
    /// </summary>
    public const long HalerePerGoin = 100;

    /// <summary>
    ///     Gets the amounts of Goins that can be bought, smallest first.
    /// </summary>
    public static IReadOnlyList<long> Packages { get; } = [100, 250, 500, 1000];

    /// <summary>
    ///     Gets the identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    ///     Gets the customer profile that gets the Goins.
    /// </summary>
    public required Guid CustomerProfileId { get; init; }

    /// <summary>
    ///     Gets the number of Goins bought.
    /// </summary>
    public required long Goins { get; init; }

    /// <summary>
    ///     Gets when the customer started the purchase.
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    ///     Gets where the purchase is.
    /// </summary>
    public TopUpStatus Status { get; init; }

    /// <summary>
    ///     Gets the provider's identifier of the payment page, or <see langword="null" /> before it was opened.
    /// </summary>
    public string? SessionId { get; init; }

    /// <summary>
    ///     Gets the provider's identifier of the payment, or <see langword="null" /> before it was paid.
    /// </summary>
    public string? PaymentId { get; init; }

    /// <summary>
    ///     Gets when the Goins were credited.
    /// </summary>
    public DateTimeOffset? PaidAt { get; init; }

    /// <summary>
    ///     Gets when the payment was last looked up.
    /// </summary>
    public DateTimeOffset? CheckedAt { get; init; }

    /// <summary>
    ///     Gets how many Goins belong to money that went back to the customer (refund, dispute).
    /// </summary>
    public long Returned { get; init; }

    /// <summary>
    ///     Gets how many of the <see cref="Returned" /> Goins were already taken from the wallet.
    /// </summary>
    public long Recovered { get; init; }

    /// <summary>
    ///     Gets the debt the admins were last told about.
    /// </summary>
    public long ReportedDebt { get; init; }

    /// <summary>
    ///     Gets the number of saved changes; a change is only saved over the version it was made from.
    /// </summary>
    public int Version { get; init; }

    /// <summary>
    ///     Gets the price in haléře.
    /// </summary>
    public long PriceHalere => this.Goins * HalerePerGoin;

    /// <summary>
    ///     Gets the Goins the customer already spent although the money for them went back.
    /// </summary>
    public long Debt => Math.Max(0, this.Returned - this.Recovered);

    /// <summary>
    ///     Marks the purchase as paid.
    /// </summary>
    /// <param name="paymentId">The provider's identifier of the payment.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The paid top-up.</returns>
    public TopUp Pay(string paymentId, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrEmpty(paymentId);
        return this.Status == TopUpStatus.Paid
            ? throw new InvalidOperationException($"Top-up {this.Id} is already paid.")
            : this with { Status = TopUpStatus.Paid, PaymentId = paymentId, PaidAt = now };
    }

    /// <summary>
    ///     Records how much of the money went back in total. A started Goin counts as a whole one.
    /// </summary>
    /// <param name="halere">The returned amount in haléře.</param>
    /// <returns>The changed top-up.</returns>
    public TopUp WithReturned(long halere)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(halere);
        long clamped = Math.Min(halere, this.PriceHalere);
        return this with { Returned = (clamped + HalerePerGoin - 1) / HalerePerGoin };
    }

    /// <summary>
    ///     Brings the wallet in line with <see cref="Returned" />: takes as many Goins as the wallet has, or gives back
    ///     what was taken too much.
    /// </summary>
    /// <param name="customerPaid">The customer's paid account.</param>
    /// <param name="available">The Goins in it, including those credited in the same step.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The changed top-up and the movement, if there is any.</returns>
    public (TopUp TopUp, LedgerTransaction? Money) Settle(Account customerPaid, long available, DateTimeOffset now)
    {
        long due = this.Returned - this.Recovered;
        if (due < 0)
        {
            return (
                this with { Recovered = this.Returned },
                LedgerTransaction.TopUpRestore(this.Id, this.Version, -due, customerPaid, now));
        }

        long taken = Math.Min(due, Math.Max(0, available));
        return taken == 0
            ? (this, null)
            : (this with { Recovered = this.Recovered + taken },
                LedgerTransaction.TopUpReturn(this.Id, this.Version, taken, customerPaid, now));
    }
}
