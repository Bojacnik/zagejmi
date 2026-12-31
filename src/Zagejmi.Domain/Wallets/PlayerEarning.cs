using System;

namespace Zagejmi.Domain.Wallets;

/// <summary>
///     What a player earned with one order.
/// </summary>
/// <param name="At">When the order was completed.</param>
/// <param name="Goins">The player's share.</param>
/// <param name="FromBonus">The part of the share the platform paid because the customer used bonus Goins.</param>
public sealed record PlayerEarning(DateTimeOffset At, long Goins, long FromBonus);
