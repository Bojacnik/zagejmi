using System;

using Zagejmi.Domain.Wallets;

namespace Zagejmi.Infrastructure.Wallets.Records;

/// <summary>
///     Database row of a player's bank payout (wallets.Payouts). See <see cref="Payout" /> for the meaning of the columns.
/// </summary>
public sealed class PayoutRecord
{
    /// <summary>Gets or sets the ID.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the player profile.</summary>
    public Guid PlayerProfileId { get; set; }

    /// <summary>Gets or sets the number of Goins.</summary>
    public long Goins { get; set; }

    /// <summary>Gets or sets the part that comes from bonuses.</summary>
    public long FromBonus { get; set; }

    /// <summary>Gets or sets when the player asked.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the encrypted account and holder.</summary>
    public string? ProtectedAccount { get; set; }

    /// <summary>Gets or sets the last digits of the account number.</summary>
    public required string AccountEnding { get; set; }

    /// <summary>Gets or sets the variable symbol.</summary>
    public long Number { get; set; }

    /// <summary>Gets or sets the state.</summary>
    public PayoutStatus Status { get; set; }

    /// <summary>Gets or sets why it was refused.</summary>
    public string? RejectReason { get; set; }

    /// <summary>Gets or sets when it was sent, refused or cancelled.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Gets or sets the admin.</summary>
    public Guid? HandledByUserId { get; set; }

    /// <summary>Gets or sets the state the last email was about.</summary>
    public PayoutStatus? NotifiedStatus { get; set; }

    /// <summary>Gets or sets how many times the email about the current state failed.</summary>
    public int NotifyFailures { get; set; }

    /// <summary>Gets or sets when the email is tried again.</summary>
    public DateTimeOffset? NotifyAfter { get; set; }

    /// <summary>Gets or sets the version.</summary>
    public int Version { get; set; }
}
