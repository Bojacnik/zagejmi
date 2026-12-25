using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Orders.Messages;

namespace Zagejmi.Application.Orders.Abstractions;

/// <summary>
///     Result of storing a message.
/// </summary>
public enum OrderMessageOutcome
{
    /// <summary>
    ///     Stored.
    /// </summary>
    Saved,

    /// <summary>
    ///     The order has closed (or does not exist); nothing was stored.
    /// </summary>
    OrderClosed,

    /// <summary>
    ///     The order already has <see cref="OrderMessage.MaxPerOrder" /> messages; nothing was stored.
    /// </summary>
    TooMany,
}

/// <summary>
///     Persists the messages of orders. The first message of an order is stored with the order itself, see
///     <see cref="IOrderRepository.PlaceAsync" />.
/// </summary>
public interface IOrderMessageRepository
{
    /// <summary>
    ///     Stores a message while its order is open. Asks for an email to the other side, unless an earlier message from
    ///     the same side is still unread.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>Whether it was stored.</returns>
    Task<OrderMessageOutcome> AddAsync(OrderMessage message, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the messages of orders.
    /// </summary>
    /// <param name="orderIds">The orders.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The messages, oldest first.</returns>
    Task<IReadOnlyList<OrderMessage>> GetAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets a value indicating whether a side has a message it has not seen.
    /// </summary>
    /// <param name="orderId">The order.</param>
    /// <param name="reader">The side.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true" /> when the other side wrote something new.</returns>
    Task<bool> HasUnreadAsync(Guid orderId, OrderRole reader, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Marks messages as seen. Only those written to the given profile in its own orders change.
    /// </summary>
    /// <param name="messageIds">The messages.</param>
    /// <param name="reader">The side that saw them.</param>
    /// <param name="readerProfileId">The profile of that side.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task.</returns>
    Task MarkReadAsync(
        IReadOnlyCollection<Guid> messageIds,
        OrderRole reader,
        Guid readerProfileId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Deletes what the profiles wrote at closed orders (their account is being deleted). Messages at finished and
    ///     reported orders stay, an admin may need them.
    /// </summary>
    /// <param name="profileIds">The profiles.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task.</returns>
    Task RemoveFromClosedAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default);
}
