using System.Collections.Generic;

namespace Zagejmi.Api.Services;

/// <summary>
///     The background of a card without a photo: a color of its own for every game and a pattern shared by similar games.
///     Our own shapes, not the games' artwork, which belongs to their publishers.
/// </summary>
public static class GameArt
{
    private const string Lanes = "repeating-linear-gradient(45deg, rgb(255 255 255 / .07) 0 2px, transparent 2px 22px)";
    private const string Target = "repeating-radial-gradient(circle at 50% 50%, transparent 0 26px, rgb(255 255 255 / .08) 26px 28px)";
    private const string Storm = "repeating-radial-gradient(circle at 100% 0%, transparent 0 30px, rgb(255 255 255 / .08) 30px 32px)";
    private const string Stripes = "repeating-linear-gradient(-20deg, rgb(255 255 255 / .05) 0 14px, transparent 14px 34px)";
    private const string Blocks = "repeating-conic-gradient(rgb(255 255 255 / .05) 0 25%, transparent 0 50%) 0 0 / 48px 48px";

    private const string Default = "background: linear-gradient(135deg, hsl(263 60% 27%), hsl(263 45% 12%))";

    private static readonly Dictionary<string, (int Hue, string Pattern)> Looks = new()
    {
        ["league-of-legends"] = (195, Lanes),
        ["dota-2"] = (12, Lanes),
        ["valorant"] = (350, Target),
        ["counter-strike-2"] = (36, Target),
        ["rainbow-six-siege"] = (165, Target),
        ["overwatch-2"] = (24, Stripes),
        ["marvel-rivals"] = (55, Stripes),
        ["rocket-league"] = (225, Stripes),
        ["fortnite"] = (290, Storm),
        ["apex-legends"] = (325, Storm),
        ["minecraft"] = (110, Blocks),
    };

    /// <summary>
    ///     Gets the CSS of the background.
    /// </summary>
    /// <param name="gameKey">The game, or <see langword="null" />; games without a look of their own get the site's violet.</param>
    /// <returns>The value of a <c>style</c> attribute.</returns>
    public static string Style(string? gameKey)
    {
        return gameKey is not null && Looks.TryGetValue(gameKey, out (int Hue, string Pattern) look)
            ? $"background: {look.Pattern}, linear-gradient(135deg, hsl({look.Hue} 55% 27%), hsl({look.Hue} 50% 11%))"
            : Default;
    }
}
