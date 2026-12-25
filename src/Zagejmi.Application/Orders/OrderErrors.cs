using System;

using Zagejmi.Application.Orders.Messages;
using Zagejmi.Domain.Orders;
using Zagejmi.Shared;

namespace Zagejmi.Application.Orders;

/// <summary>
///     Errors shared by the order use cases.
/// </summary>
internal static class OrderErrors
{
    /// <summary>
    ///     Ghosts can only browse.
    /// </summary>
    public static readonly ErrorDetail GhostMode = new(
        "User.GhostMode",
        "V režimu ducha si můžeš web jen prohlížet. Pro objednávky režim ducha vypni.",
        ErrorType.Forbidden);

    /// <summary>
    ///     Someone else changed the order first.
    /// </summary>
    public static readonly ErrorDetail Changed = new(
        "Order.Changed",
        "Objednávka se mezitím změnila. Načti ji prosím znovu.",
        ErrorType.Conflict);

    /// <summary>
    ///     The user is not on the side of the order the action needs.
    /// </summary>
    public static readonly ErrorDetail NotYours = new(
        "Order.NotYours",
        "K této objednávce nemáš přístup.",
        ErrorType.Forbidden);

    /// <summary>
    ///     There is no text to send.
    /// </summary>
    public static readonly ErrorDetail MessageEmpty = ErrorDetail.Validation("OrderMessage.Empty", "Napiš nejdřív text vzkazu.");

    /// <summary>
    ///     The message is too long.
    /// </summary>
    public static readonly ErrorDetail MessageTooLong = ErrorDetail.Validation(
        "OrderMessage.TooLong",
        $"Vzkaz může mít nejvýš {OrderMessage.MaxLength} znaků.");

    /// <summary>
    ///     The order has too many messages.
    /// </summary>
    public static readonly ErrorDetail TooManyMessages = ErrorDetail.Validation(
        "OrderMessage.TooMany",
        $"U objednávky už je {OrderMessage.MaxPerOrder} vzkazů, víc se jich nevejde.");

    /// <summary>
    ///     The order has closed, its messages can only be read.
    /// </summary>
    public static readonly ErrorDetail MessagesClosed = new(
        "OrderMessage.Closed",
        "Objednávka už je uzavřená, vzkazy si můžeš jen přečíst.",
        ErrorType.Conflict);

    /// <summary>
    ///     An admin is the customer or the player of the order they want to decide.
    /// </summary>
    public static readonly ErrorDetail OwnDispute = new(
        "Order.OwnDispute",
        "Spor o vlastní objednávku musí rozhodnout jiný administrátor.",
        ErrorType.Forbidden);

    /// <summary>
    ///     The order does not exist (or the user may not see it).
    /// </summary>
    /// <param name="orderId">The order.</param>
    /// <returns>The error.</returns>
    public static ErrorDetail NotFound(Guid orderId) => ErrorDetail.NotFound(nameof(Order), orderId);

    /// <summary>
    ///     The customer cannot pay.
    /// </summary>
    /// <param name="total">The price.</param>
    /// <param name="available">The customer's balance.</param>
    /// <returns>The error.</returns>
    public static ErrorDetail InsufficientFunds(long total, long available) => ErrorDetail.Validation(
        "Order.InsufficientFunds",
        $"Na objednávku potřebuješ {CzechText.Goins(total)}, ale v peněžence máš {CzechText.Goins(available)}.");

    /// <summary>
    ///     A payment for Goins went back to the customer after they had spent the Goins.
    /// </summary>
    /// <param name="debt">How many Goins are missing.</param>
    /// <returns>The error.</returns>
    public static ErrorDetail Debt(long debt) => new(
        "Order.Debt",
        $"Platba za dobití se ti vrátila, ale Goiny z ní už jsou utracené. Než si něco objednáš, dobij si {CzechText.Goins(debt)}.",
        ErrorType.Conflict);

    /// <summary>
    ///     The player changed the price after the customer opened the order.
    /// </summary>
    /// <param name="price">The current price of one unit.</param>
    /// <returns>The error.</returns>
    public static ErrorDetail PriceChanged(long price) => new(
        "Order.PriceChanged",
        $"Cena služby se mezitím změnila na {CzechText.Goins(price)}. Načti prosím stránku znovu.",
        ErrorType.Conflict);
}
