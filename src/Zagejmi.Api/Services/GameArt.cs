using System.Collections.Generic;

using Zagejmi.Application.Profiles.SearchServices;

namespace Zagejmi.Api.Services;

/// <summary>
///     The picture and the color of every game. The pictures are our own 3D scenes, not the games' artwork, which belongs
///     to their publishers.
/// </summary>
public static class GameArt
{
    /// <summary>
    ///     The site's violet, used when no game is chosen.
    /// </summary>
    public const int DefaultHue = 262;

    /// <summary>
    ///     The picture for all games together.
    /// </summary>
    public const string AllGames = "img/games/all.webp";

    private const string WithoutGame = "img/games/no-game.webp";

    private static readonly Dictionary<string, int> Hues = new()
    {
        ["league-of-legends"] = 192,
        ["valorant"] = 348,
        ["counter-strike-2"] = 38,
        ["dota-2"] = 8,
        ["overwatch-2"] = 24,
        ["marvel-rivals"] = 50,
        ["fortnite"] = 278,
        ["apex-legends"] = 318,
        ["rocket-league"] = 224,
        ["rainbow-six-siege"] = 168,
        ["minecraft"] = 135,
        [SearchServicesQuery.NoGameKey] = 255,
    };

    /// <summary>
    ///     Gets the CSS variable the <c>art-*</c> classes in app.css take their color from.
    /// </summary>
    /// <param name="gameKey">The game, or <see langword="null" />.</param>
    /// <returns>The value of a <c>style</c> attribute.</returns>
    public static string Style(string? gameKey)
    {
        return $"--hue: {(gameKey is null ? DefaultHue : Hues.GetValueOrDefault(gameKey, DefaultHue))}";
    }

    /// <summary>
    ///     Gets the picture of a game.
    /// </summary>
    /// <param name="gameKey">The game; anything else gets the picture for services without a game.</param>
    /// <returns>The path under wwwroot, for <c>Assets[…]</c>.</returns>
    public static string Image(string? gameKey)
    {
        return gameKey is not null && gameKey != SearchServicesQuery.NoGameKey && Hues.ContainsKey(gameKey)
            ? $"img/games/{gameKey}.webp"
            : WithoutGame;
    }
}
