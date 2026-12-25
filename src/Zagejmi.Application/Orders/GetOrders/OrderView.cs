using System;
using System.Collections.Generic;
using System.Linq;

using Zagejmi.Application.Orders.Messages;
using Zagejmi.Application.Profiles;
using Zagejmi.Domain.Orders;

namespace Zagejmi.Application.Orders.GetOrders;

/// <summary>
///     An order as one of its sides (or an admin) sees it.
/// </summary>
/// <param name="Order">The order.</param>
/// <param name="Customer">The ordering customer.</param>
/// <param name="Player">The player providing the service.</param>
/// <param name="Actions">What the viewer can do with it now.</param>
/// <param name="HasReview">Whether the customer has already reviewed it (only filled for the customer's own list).</param>
public sealed record OrderView(
    Order Order,
    ProfileCard Customer,
    ProfileCard Player,
    IReadOnlyList<OrderAction> Actions,
    bool HasReview = false)
{
    /// <summary>
    ///     Gets the messages of the order, oldest first.
    /// </summary>
    public IReadOnlyList<OrderMessage> Messages { get; init; } = [];

    /// <summary>
    ///     Gets the messages a side has not seen yet.
    /// </summary>
    /// <param name="reader">The side.</param>
    /// <returns>The messages.</returns>
    public IEnumerable<Guid> UnreadFor(OrderRole reader) =>
        this.Messages.Where(m => m.From != reader && m.ReadAt is null).Select(m => m.Id);
}
