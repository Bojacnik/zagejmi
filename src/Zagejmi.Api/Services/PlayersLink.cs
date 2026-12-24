using System;
using System.Collections.Generic;

using Zagejmi.Application.Profiles;
using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Services;

/// <summary>
///     Addresses of the player catalog (the home page) with its filters: ?game= a <see cref="GameCatalog" /> key and
///     ?gender= a <see cref="GenderGroup" /> name.
/// </summary>
public static class PlayersLink
{
    /// <summary>
    ///     Builds the catalog address, or a player's address that keeps the filters for when the popup closes.
    /// </summary>
    /// <param name="gameKey">The game key, or <see langword="null" />; unknown games are left out.</param>
    /// <param name="gender">The gender group, or <see langword="null" /> for everyone.</param>
    /// <param name="playerId">The player whose popup opens, or <see langword="null" /> for the catalog.</param>
    /// <returns>The address, such as <c>/?game=valorant&amp;gender=Women</c>.</returns>
    public static string For(string? gameKey, GenderGroup? gender, Guid? playerId = null)
    {
        List<string> parts = [];
        if (GameCatalog.Find(gameKey) is { } game)
        {
            parts.Add($"game={game.Key}");
        }

        if (gender is { } group)
        {
            parts.Add($"gender={group}");
        }

        string path = playerId is { } id ? $"/players/{id}" : "/";
        return parts.Count == 0 ? path : $"{path}?{string.Join('&', parts)}";
    }

    /// <summary>
    ///     Reads the gender group from the address.
    /// </summary>
    /// <param name="value">The query value.</param>
    /// <returns>The group, or <see langword="null" /> (everyone) for a missing or unknown value.</returns>
    public static GenderGroup? Group(string? value)
    {
        return Enum.TryParse(value, ignoreCase: true, out GenderGroup group) && Enum.IsDefined(group) ? group : null;
    }
}
