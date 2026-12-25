using System;

namespace Zagejmi.Application.Orders.Notices;

/// <summary>
///     What an order email is about.
/// </summary>
public enum OrderNoticeKind
{
    /// <summary>A new order waits for the player.</summary>
    Placed,

    /// <summary>The time to accept the order is running out.</summary>
    AcceptReminder,

    /// <summary>The player accepted.</summary>
    Accepted,

    /// <summary>The order was cancelled; <see cref="Zagejmi.Domain.Orders.Order.Cancellation" /> says why.</summary>
    Cancelled,

    /// <summary>The player marked the service as finished, the customer should confirm.</summary>
    Finished,

    /// <summary>The order was confirmed (or the time to confirm it ran out).</summary>
    Completed,

    /// <summary>The customer reported a problem.</summary>
    Reported,

    /// <summary>An admin decided a reported order.</summary>
    Resolved,

    /// <summary>
    ///     The other side wrote a message.
    /// </summary>
    Message,
}

/// <summary>
///     Who gets an order email.
/// </summary>
public enum OrderNoticeRecipient
{
    /// <summary>The ordering customer.</summary>
    Customer,

    /// <summary>The player providing the service.</summary>
    Player,

    /// <summary>Every admin.</summary>
    Admin,
}

/// <summary>
///     An email an order change asks for. It is stored with the change and sent later, see
///     <see cref="DeliverOrderNoticesHandler" />.
/// </summary>
/// <param name="Kind">What it is about.</param>
/// <param name="Recipient">Who gets it.</param>
/// <param name="SendAfter">When to send it.</param>
public sealed record OrderNotice(OrderNoticeKind Kind, OrderNoticeRecipient Recipient, DateTimeOffset SendAfter);
