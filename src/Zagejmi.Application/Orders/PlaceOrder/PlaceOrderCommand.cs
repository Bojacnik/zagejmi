using System;

namespace Zagejmi.Application.Orders.PlaceOrder;

/// <summary>
///     A customer orders a service.
/// </summary>
/// <param name="UserId">The signed-in user; the order is placed by their customer profile.</param>
/// <param name="ServiceId">The service.</param>
/// <param name="Quantity">How many units (1–10).</param>
/// <param name="ExpectedUnitPrice">The price of one unit the customer agreed to; the order fails if it has changed.</param>
/// <param name="Message">An optional first message for the player, who sees it before accepting.</param>
public sealed record PlaceOrderCommand(Guid UserId, Guid ServiceId, int Quantity, long ExpectedUnitPrice, string? Message = null);
