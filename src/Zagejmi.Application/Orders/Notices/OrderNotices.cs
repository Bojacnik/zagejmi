using System;
using System.Collections.Generic;

using Zagejmi.Application.Orders.Messages;
using Zagejmi.Domain.Orders;

namespace Zagejmi.Application.Orders.Notices;

/// <summary>
///     Decides which emails an order change asks for.
/// </summary>
public static class OrderNotices
{
    /// <summary>
    ///     How long before the accept deadline the player is reminded.
    /// </summary>
    public static readonly TimeSpan ReminderLead = TimeSpan.FromHours(12);

    /// <summary>
    ///     How long the email about a new message waits. Somebody looking at the order reads it sooner and gets none.
    /// </summary>
    public static readonly TimeSpan MessageDelay = TimeSpan.FromMinutes(1);

    // Deleting an account cancels its orders first and removes the user last. By the time this passes the deleted
    // account no longer has an address, so only the other side gets the email.
    private static readonly TimeSpan AccountDeletionDelay = TimeSpan.FromMinutes(2);

    /// <summary>
    ///     Gets the emails for the state the order has just reached.
    /// </summary>
    /// <param name="order">The order right after it was placed or changed.</param>
    /// <returns>The emails to store with the change.</returns>
    public static IReadOnlyList<OrderNotice> For(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);
        switch (order.Status)
        {
            case OrderStatus.Pending:
                OrderNotice placed = new(OrderNoticeKind.Placed, OrderNoticeRecipient.Player, order.CreatedAt);
                DateTimeOffset remindAt = order.AcceptDeadline - ReminderLead;
                return remindAt > order.CreatedAt
                    ? [placed, new OrderNotice(OrderNoticeKind.AcceptReminder, OrderNoticeRecipient.Player, remindAt)]
                    : [placed];

            case OrderStatus.Active:
                return [new OrderNotice(OrderNoticeKind.Accepted, OrderNoticeRecipient.Customer, order.AcceptedAt!.Value)];

            case OrderStatus.Finished:
                return [new OrderNotice(OrderNoticeKind.Finished, OrderNoticeRecipient.Customer, order.FinishedAt!.Value)];

            case OrderStatus.Disputed:
                return
                [
                    new OrderNotice(OrderNoticeKind.Reported, OrderNoticeRecipient.Player, order.DisputedAt!.Value),
                    new OrderNotice(OrderNoticeKind.Reported, OrderNoticeRecipient.Admin, order.DisputedAt!.Value),
                ];

            case OrderStatus.Completed or OrderStatus.Cancelled when order.ResolvedByUserId is not null:
                return ToBoth(OrderNoticeKind.Resolved, order.ClosedAt!.Value);

            case OrderStatus.Completed:
                return [new OrderNotice(OrderNoticeKind.Completed, OrderNoticeRecipient.Player, order.ClosedAt!.Value)];

            case OrderStatus.Cancelled when order.Cancellation == OrderCancellation.AccountDeleted:
                return ToBoth(OrderNoticeKind.Cancelled, order.ClosedAt!.Value + AccountDeletionDelay);

            case OrderStatus.Cancelled:
                OrderNoticeRecipient other = order.Cancellation == OrderCancellation.CustomerCancelled
                    ? OrderNoticeRecipient.Player
                    : OrderNoticeRecipient.Customer;
                return [new OrderNotice(OrderNoticeKind.Cancelled, other, order.ClosedAt!.Value)];

            default:
                throw new ArgumentOutOfRangeException(nameof(order), order.Status, "Unknown order status.");
        }
    }

    /// <summary>
    ///     Gets a value indicating whether an email still makes sense. One that asks for an action is pointless once the
    ///     order has moved on.
    /// </summary>
    /// <param name="kind">What the email is about.</param>
    /// <param name="order">The order as it is now.</param>
    /// <returns><see langword="true" /> to send it.</returns>
    public static bool IsCurrent(OrderNoticeKind kind, Order order)
    {
        ArgumentNullException.ThrowIfNull(order);
        return kind switch
        {
            OrderNoticeKind.Placed or OrderNoticeKind.AcceptReminder => order.Status == OrderStatus.Pending,
            OrderNoticeKind.Finished => order.Status == OrderStatus.Finished,
            OrderNoticeKind.Reported => order.Status == OrderStatus.Disputed,
            _ => true,
        };
    }

    /// <summary>
    ///     Gets the email that tells the other side about a message.
    /// </summary>
    /// <param name="message">The new message.</param>
    /// <returns>The email.</returns>
    public static OrderNotice For(OrderMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new OrderNotice(
            OrderNoticeKind.Message,
            message.From == OrderRole.Customer ? OrderNoticeRecipient.Player : OrderNoticeRecipient.Customer,
            message.SentAt + MessageDelay);
    }

    private static OrderNotice[] ToBoth(OrderNoticeKind kind, DateTimeOffset sendAfter) =>
    [
        new(kind, OrderNoticeRecipient.Customer, sendAfter),
        new(kind, OrderNoticeRecipient.Player, sendAfter),
    ];
}
