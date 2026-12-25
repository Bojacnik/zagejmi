using System;

using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Orders.Notices;

namespace Zagejmi.Infrastructure.Wallets.Records;

/// <summary>
///     Database row of an order email (wallets.OrderNotices), stored in the same transaction as the order change that
///     asked for it and sent later. Finished rows stay, so it can be looked up what was sent.
/// </summary>
public sealed class OrderNoticeRecord
{
    /// <summary>Gets or sets the ID.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the order.</summary>
    public Guid OrderId { get; set; }

    /// <summary>Gets or sets what the email is about.</summary>
    public OrderNoticeKind Kind { get; set; }

    /// <summary>Gets or sets who gets it.</summary>
    public OrderNoticeRecipient Recipient { get; set; }

    /// <summary>Gets or sets when to send it (moved later by failed attempts).</summary>
    public DateTimeOffset SendAfter { get; set; }

    /// <summary>Gets or sets how many attempts failed.</summary>
    public int Attempts { get; set; }

    /// <summary>Gets or sets when it was finished, or <see langword="null" /> while it waits.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>Gets or sets how it ended.</summary>
    public OrderNoticeResult? Result { get; set; }
}
