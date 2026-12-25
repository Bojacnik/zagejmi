namespace Zagejmi.Application.Orders;

/// <summary>
///     What a player's orders say about them. Only orders that were completed with the service provided
///     count, and not those paid only with bonus Goins: they cost the customer nothing, so badges could be had for free.
/// </summary>
/// <param name="Completed">How many such orders the player has.</param>
/// <param name="Customers">How many different customers ordered them.</param>
/// <param name="ReturningCustomers">How many of those customers ordered more than once.</param>
/// <param name="Recent">How many of the orders were completed lately (since the time given to the query).</param>
/// <param name="Streak">
///     How many of the orders came after the last time the player let someone down: left an order unanswered until it
///     expired, or the money was returned after a reported problem. Declining an order in time is fine.
/// </param>
public sealed record PlayerOrderStats(int Completed, int Customers, int ReturningCustomers, int Recent, int Streak)
{
    /// <summary>
    ///     Gets the stats of a player without any completed order.
    /// </summary>
    public static PlayerOrderStats None { get; } = new(0, 0, 0, 0, 0);
}
