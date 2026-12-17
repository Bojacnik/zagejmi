using System;
using System.Collections.Generic;

using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Services;

/// <summary>
///     The address of Služby with a search already filled in: the home page search links there and Služby reads the
///     same parameters back (?q= search text, ?game= a <see cref="GameCatalog" /> key).
/// </summary>
public static class ServicesLink
{
    /// <summary>
    ///     The query parameter with the search text.
    /// </summary>
    public const string SearchParameter = "q";

    /// <summary>
    ///     The query parameter with the game key.
    /// </summary>
    public const string GameParameter = "game";

    /// <summary>
    ///     Builds the Služby address for a search; blank text and unknown games are left out.
    /// </summary>
    /// <param name="search">The search text, or <see langword="null" />.</param>
    /// <param name="gameKey">The game key, or <see langword="null" />.</param>
    /// <returns>The address, such as <c>/services?q=coach&amp;game=valorant</c>.</returns>
    public static string For(string? search, string? gameKey)
    {
        List<string> parts = [];
        if (!string.IsNullOrWhiteSpace(search))
        {
            parts.Add($"{SearchParameter}={Uri.EscapeDataString(search.Trim())}");
        }

        if (KnownGame(gameKey) is { } game)
        {
            parts.Add($"{GameParameter}={game}");
        }

        return parts.Count == 0 ? "/services" : $"/services?{string.Join('&', parts)}";
    }

    /// <summary>
    ///     Returns the key when it names a game in the catalog, otherwise <see langword="null" />.
    /// </summary>
    /// <param name="gameKey">The key from the address.</param>
    /// <returns>The key, or <see langword="null" />.</returns>
    public static string? KnownGame(string? gameKey)
    {
        return GameCatalog.Find(gameKey)?.Key;
    }
}
