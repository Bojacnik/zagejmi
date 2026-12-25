using System;
using System.Linq;

using Zagejmi.Domain.Orders;

namespace Zagejmi.Application.Orders.Messages;

/// <summary>
///     A short message at an order, from one side to the other.
/// </summary>
/// <param name="Id">The message.</param>
/// <param name="OrderId">The order.</param>
/// <param name="From">The side that wrote it.</param>
/// <param name="Text">The text, see <see cref="Clean" />.</param>
/// <param name="SentAt">When it was sent.</param>
/// <param name="ReadAt">When the other side saw it.</param>
public sealed record OrderMessage(
    Guid Id,
    Guid OrderId,
    OrderRole From,
    string Text,
    DateTimeOffset SentAt,
    DateTimeOffset? ReadAt = null)
{
    /// <summary>
    ///     The longest text.
    /// </summary>
    public const int MaxLength = 1000;

    /// <summary>
    ///     The most messages one order can have.
    /// </summary>
    public const int MaxPerOrder = 200;

    /// <summary>
    ///     Gets a value indicating whether the sides can still write: from placing the order until it closes.
    /// </summary>
    /// <param name="status">The state of the order.</param>
    /// <returns><see langword="true" /> until the order is completed or cancelled.</returns>
    public static bool CanWrite(OrderStatus status) => status is not (OrderStatus.Completed or OrderStatus.Cancelled);

    /// <summary>
    ///     Trims a text and drops control characters other than line breaks.
    /// </summary>
    /// <param name="text">What the user typed.</param>
    /// <returns>The text to store; empty when there is nothing to send.</returns>
    public static string Clean(string? text) =>
        new string([.. (text ?? string.Empty).ReplaceLineEndings("\n").Where(c => c == '\n' || !char.IsControl(c))]).Trim();
}
