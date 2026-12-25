using System;

using Zagejmi.Domain.Wallets;

namespace Zagejmi.Infrastructure.Wallets.Records;

/// <summary>
///     Database row of a purchase of Goins (wallets.TopUps). See <see cref="TopUp" /> for the meaning of the columns.
/// </summary>
public sealed class TopUpRecord
{
    /// <summary>Gets or sets the ID.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the customer profile.</summary>
    public Guid CustomerProfileId { get; set; }

    /// <summary>Gets or sets the number of Goins bought.</summary>
    public long Goins { get; set; }

    /// <summary>Gets or sets when it was started.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the state.</summary>
    public TopUpStatus Status { get; set; }

    /// <summary>Gets or sets the payment page.</summary>
    public string? SessionId { get; set; }

    /// <summary>Gets or sets the payment.</summary>
    public string? PaymentId { get; set; }

    /// <summary>Gets or sets when it was paid.</summary>
    public DateTimeOffset? PaidAt { get; set; }

    /// <summary>Gets or sets when the payment was last looked up.</summary>
    public DateTimeOffset? CheckedAt { get; set; }

    /// <summary>Gets or sets the Goins whose money went back.</summary>
    public long Returned { get; set; }

    /// <summary>Gets or sets the Goins already taken back.</summary>
    public long Recovered { get; set; }

    /// <summary>Gets or sets the debt the admins know about.</summary>
    public long ReportedDebt { get; set; }

    /// <summary>Gets or sets the version.</summary>
    public int Version { get; set; }
}
