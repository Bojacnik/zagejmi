using System;
using System.Collections.Generic;
using System.Linq;

using Zagejmi.Domain.Games;
using Zagejmi.Domain.Profiles.Players;

namespace Zagejmi.Application.Profiles.SearchPlayers;

/// <summary>
///     What a player's card says about their services: one game, the rank in it and the price.
/// </summary>
/// <param name="GameKey">The game, or <see langword="null" /> when the services are not tied to one.</param>
/// <param name="RankKey">The player's highest rank in that game, if given.</param>
/// <param name="Price">The lowest price in Goins.</param>
/// <param name="PriceUnit">The unit of that price, if given.</param>
/// <param name="IsFrom">Whether other services cost more, so the price reads "od".</param>
public sealed record PlayerOffer(string? GameKey, string? RankKey, long Price, string? PriceUnit, bool IsFrom)
{
    /// <summary>
    ///     Sums up a player's services for the card.
    /// </summary>
    /// <param name="services">The player's services that match the visitor's filters; unavailable ones are ignored.</param>
    /// <param name="gameKey">
    ///     The game the visitor filters by; <see langword="null" /> picks the game with the most services (on a tie the
    ///     one offered first).
    /// </param>
    /// <param name="cheapestFirst">
    ///     Whether to show the game of the cheapest service instead, so that a list sorted by price shows the price it is
    ///     sorted by.
    /// </param>
    /// <returns>The offer, or <see langword="null" /> when no available service matches.</returns>
    public static PlayerOffer? From(IEnumerable<PlayerService> services, string? gameKey, bool cheapestFirst = false)
    {
        List<PlayerService> available = [.. services.Where(s => s.IsAvailable).OrderBy(s => s.CreatedAt)];
        if (cheapestFirst && gameKey is null && available.MinBy(s => s.Price) is { } best)
        {
            // Also when it has no game: then only the other services without one count.
            available = [.. available.Where(s => s.GameKey == best.GameKey)];
        }

        Game? game = GameCatalog.Find(gameKey) ?? GameCatalog.Find(available
            .Where(s => GameCatalog.Find(s.GameKey) is not null)
            .GroupBy(s => s.GameKey)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault()?.Key);

        // Without any game (just a chat, for example) the price still comes from all services.
        List<PlayerService> shown = game is null ? available : [.. available.Where(s => s.GameKey == game.Key)];
        if (shown.Count == 0)
        {
            return null;
        }

        PlayerService cheapest = shown.MinBy(s => s.Price)!;
        GameRank? rank = shown.Select(s => game?.FindRank(s.RankKey)).OfType<GameRank>().MaxBy(r => r.Order);
        return new PlayerOffer(
            game?.Key,
            rank?.Key,
            cheapest.Price,
            string.IsNullOrWhiteSpace(cheapest.PriceUnit) ? null : cheapest.PriceUnit,
            shown.Any(s => s.Price != cheapest.Price));
    }
}
