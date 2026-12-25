using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Services;

/// <summary>
///     The address parameters that open Služby with a search already filled in (?q= search text, ?game= a <see cref="GameCatalog" /> key).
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
    ///     Returns the key when it names a game in the catalog, otherwise <see langword="null" />.
    /// </summary>
    /// <param name="gameKey">The key from the address.</param>
    /// <returns>The key, or <see langword="null" />.</returns>
    public static string? KnownGame(string? gameKey)
    {
        return GameCatalog.Find(gameKey)?.Key;
    }
}
