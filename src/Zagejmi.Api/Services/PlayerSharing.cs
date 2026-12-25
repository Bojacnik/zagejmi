using System;
using System.Collections.Generic;
using System.Linq;

using Zagejmi.Api.Localization;
using Zagejmi.Application.Profiles.GetPlayerDetail;
using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Services;

/// <summary>
///     The texts of a player's page outside the site: the browser tab and link previews (Discord, search engines).
/// </summary>
public static class PlayerSharing
{
    /// <summary>
    ///     The longest description; previews cut longer ones anyway.
    /// </summary>
    public const int DescriptionMaxLength = 200;

    /// <summary>
    ///     Gets the title: the player and the game they offer most.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>For example „LucyFrost · League of Legends“.</returns>
    public static string Title(PlayerDetail player)
    {
        ArgumentNullException.ThrowIfNull(player);
        Game? game = Available(player)
            .Select(s => GameCatalog.Find(s.GameKey))
            .OfType<Game>()
            .GroupBy(g => g)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault()?.Key;
        return game is null ? player.DisplayName : $"{player.DisplayName} · {game.Name}";
    }

    /// <summary>
    ///     Gets the description: the lowest price and what the player says about themselves.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>One line of at most <see cref="DescriptionMaxLength" /> characters.</returns>
    public static string Description(PlayerDetail player)
    {
        ArgumentNullException.ThrowIfNull(player);
        List<string> parts = [];
        if (Available(player).MinBy(s => s.Price) is { } cheapest)
        {
            parts.Add($"Od {CzechLabels.Goins(cheapest.Price)} {cheapest.PriceUnit}".TrimEnd() + ".");
        }

        if (!string.IsNullOrWhiteSpace(player.Description))
        {
            parts.Add(string.Join(' ', player.Description.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        }

        string text = parts.Count == 0 ? "Profil na Zagejmi." : string.Join(' ', parts);
        return text.Length <= DescriptionMaxLength ? text : text[..(DescriptionMaxLength - 1)] + "…";
    }

    /// <summary>
    ///     Gets the full address of a preview image; previews do not accept relative ones.
    /// </summary>
    /// <param name="publicBaseUrl">The public address of the site.</param>
    /// <param name="imageId">The image, if any.</param>
    /// <returns>The address, or <see langword="null" /> without an image or a public address.</returns>
    public static string? ImageUrl(string? publicBaseUrl, Guid? imageId)
    {
        return string.IsNullOrWhiteSpace(publicBaseUrl) || ImageUrls.For(imageId) is not { } path
            ? null
            : publicBaseUrl.TrimEnd('/') + path;
    }

    private static IEnumerable<PlayerServiceItem> Available(PlayerDetail player)
    {
        return player.Services.Where(s => s.IsAvailable);
    }
}
