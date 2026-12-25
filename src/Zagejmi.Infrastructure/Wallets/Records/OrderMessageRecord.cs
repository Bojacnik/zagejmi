using System;

using Zagejmi.Application.Orders;

namespace Zagejmi.Infrastructure.Wallets.Records;

/// <summary>
///     Database row of a message at an order.
/// </summary>
public sealed class OrderMessageRecord
{
    /// <summary>Gets or sets the message.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the order.</summary>
    public Guid OrderId { get; set; }

    /// <summary>Gets or sets the side that wrote it.</summary>
    public OrderRole From { get; set; }

    /// <summary>Gets or sets the text.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets when it was sent.</summary>
    public DateTimeOffset SentAt { get; set; }

    /// <summary>Gets or sets when the other side saw it.</summary>
    public DateTimeOffset? ReadAt { get; set; }
}
