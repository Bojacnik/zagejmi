using System;
using System.Collections.Generic;
using System.Linq;

namespace Zagejmi.Domain.Wallets;

/// <summary>
///     A player's request to get earnings on a bank account. An admin sends the money by hand: 1 Goin = 1 CZK. The Goins
///     leave the wallet when the player asks and come back when the request is cancelled or refused.
/// </summary>
public sealed record Payout
{
    /// <summary>
    ///     The smallest payout.
    /// </summary>
    public const long MinGoins = 500;

    /// <summary>
    ///     The longest reason for refusing a payout.
    /// </summary>
    public const int RejectReasonMaxLength = 500;

    /// <summary>
    ///     How long after the order was completed an earning can be paid out.
    /// </summary>
    public static readonly TimeSpan Hold = TimeSpan.FromDays(14);

    /// <summary>
    ///     Gets the identifier.
    /// </summary>
    public required Guid Id { get; init; }

    /// <summary>
    ///     Gets the player profile.
    /// </summary>
    public required Guid PlayerProfileId { get; init; }

    /// <summary>
    ///     Gets the number of Goins.
    /// </summary>
    public required long Goins { get; init; }

    /// <summary>
    ///     Gets how many of the Goins the platform paid because customers used bonus Goins (see <see cref="BonusShare" />).
    /// </summary>
    public required long FromBonus { get; init; }

    /// <summary>
    ///     Gets when the player asked.
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    ///     Gets the encrypted account and its holder, or <see langword="null" /> once they are not needed.
    /// </summary>
    public required string? ProtectedAccount { get; init; }

    /// <summary>
    ///     Gets the last digits of the account number, empty once they are not needed.
    /// </summary>
    public required string AccountEnding { get; init; }

    /// <summary>
    ///     Gets the number the bank transfer carries (variable symbol). The database assigns it.
    /// </summary>
    public long Number { get; init; }

    /// <summary>
    ///     Gets where the payout is.
    /// </summary>
    public PayoutStatus Status { get; init; }

    /// <summary>
    ///     Gets why an admin refused it.
    /// </summary>
    public string? RejectReason { get; init; }

    /// <summary>
    ///     Gets when it was sent, refused or cancelled.
    /// </summary>
    public DateTimeOffset? ClosedAt { get; init; }

    /// <summary>
    ///     Gets the admin who handled it last.
    /// </summary>
    public Guid? HandledByUserId { get; init; }

    /// <summary>
    ///     Gets the status the last email was about.
    /// </summary>
    public PayoutStatus? NotifiedStatus { get; init; }

    /// <summary>
    ///     Gets how many times the email about the current status failed.
    /// </summary>
    public int NotifyFailures { get; init; }

    /// <summary>
    ///     Gets when the email is tried again, or <see langword="null" /> when it can go out now.
    /// </summary>
    public DateTimeOffset? NotifyAfter { get; init; }

    /// <summary>
    ///     Gets the number of saved changes; a change is only saved over the version it was made from.
    /// </summary>
    public int Version { get; init; }

    /// <summary>
    ///     Gets a value indicating whether it is still waiting for an admin. A player can have only one such payout.
    /// </summary>
    public bool IsOpen => this.Status is PayoutStatus.Requested or PayoutStatus.Sending;

    /// <summary>
    ///     Says how much a player can ask for: everything except what was earned recently.
    /// </summary>
    /// <param name="balance">The balance of the earnings.</param>
    /// <param name="earnings">The player's earnings.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The number of Goins.</returns>
    public static long Available(long balance, IReadOnlyList<PlayerEarning> earnings, DateTimeOffset now) =>
        Math.Max(0, balance - earnings.Where(e => e.At > now - Hold).Sum(e => e.Goins));

    /// <summary>
    ///     Says how many Goins of a payout come from bonuses. Payouts use up the oldest earnings first, and the bonus part
    ///     of an earning before the rest, so this is the most it can be.
    /// </summary>
    /// <param name="oldestFirst">The player's earnings, oldest first.</param>
    /// <param name="alreadyPaid">The Goins paid out before.</param>
    /// <param name="goins">The Goins of this payout.</param>
    /// <returns>The number of Goins.</returns>
    public static long BonusShare(IReadOnlyList<PlayerEarning> oldestFirst, long alreadyPaid, long goins)
    {
        ArgumentNullException.ThrowIfNull(oldestFirst);
        long end = alreadyPaid + goins;
        long start = 0;
        long share = 0;
        foreach (PlayerEarning earning in oldestFirst)
        {
            long bonusEnd = start + earning.FromBonus;
            share += Math.Max(0, Math.Min(end, bonusEnd) - Math.Max(alreadyPaid, start));
            start += earning.Goins;
        }

        return share;
    }

    /// <summary>
    ///     An admin starts sending the money; from now on the player cannot cancel.
    /// </summary>
    /// <param name="adminUserId">The admin.</param>
    /// <returns>The changed payout.</returns>
    public Payout StartSending(Guid adminUserId)
    {
        this.Ensure(this.Status == PayoutStatus.Requested);
        return this with { Status = PayoutStatus.Sending, HandledByUserId = adminUserId };
    }

    /// <summary>
    ///     Another admin continues instead of the one who started.
    /// </summary>
    /// <param name="adminUserId">The admin who continues.</param>
    /// <returns>The changed payout.</returns>
    public Payout TakeOver(Guid adminUserId)
    {
        this.Ensure(this.Status == PayoutStatus.Sending);
        return this with { HandledByUserId = adminUserId };
    }

    /// <summary>
    ///     The admin sent the money.
    /// </summary>
    /// <param name="adminUserId">The admin.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The changed payout.</returns>
    public Payout MarkPaid(Guid adminUserId, DateTimeOffset now)
    {
        this.Ensure(this.Status == PayoutStatus.Sending);
        return this with { Status = PayoutStatus.Paid, HandledByUserId = adminUserId, ClosedAt = now, NotifyFailures = 0, NotifyAfter = null };
    }

    /// <summary>
    ///     The admin refuses the payout, before or while sending it.
    /// </summary>
    /// <param name="adminUserId">The admin.</param>
    /// <param name="reason">The reason the player will read.</param>
    /// <param name="earnings">The player's <see cref="AccountKind.PlayerEarnings" /> account.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The changed payout and the returned Goins.</returns>
    public (Payout Payout, LedgerTransaction Money) Reject(Guid adminUserId, string reason, Account earnings, DateTimeOffset now)
    {
        this.Ensure(this.IsOpen);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        string trimmed = reason.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, RejectReasonMaxLength, nameof(reason));
        return this.Return(this with { Status = PayoutStatus.Rejected, RejectReason = trimmed, HandledByUserId = adminUserId }, earnings, now);
    }

    /// <summary>
    ///     The player takes the request back, only before an admin started.
    /// </summary>
    /// <param name="earnings">The player's <see cref="AccountKind.PlayerEarnings" /> account.</param>
    /// <param name="now">The current time.</param>
    /// <returns>The changed payout and the returned Goins.</returns>
    public (Payout Payout, LedgerTransaction Money) Cancel(Account earnings, DateTimeOffset now)
    {
        this.Ensure(this.Status == PayoutStatus.Requested);
        return this.Return(this with { Status = PayoutStatus.Cancelled }, earnings, now);
    }

    private (Payout Payout, LedgerTransaction Money) Return(Payout closed, Account earnings, DateTimeOffset now) => (
        closed with { ClosedAt = now, ProtectedAccount = null, AccountEnding = string.Empty, NotifyFailures = 0, NotifyAfter = null },
        LedgerTransaction.PayoutReturn(this.Id, this.Goins, earnings, now));

    private void Ensure(bool allowed)
    {
        if (!allowed)
        {
            throw new InvalidOperationException($"Payout {this.Id} is {this.Status}.");
        }
    }
}
