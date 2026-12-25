using System;

using Zagejmi.Application.Profiles.Badges;

namespace Zagejmi.Api.Services;

/// <summary>
///     The characters shown for players without a photo, and the pictures and names of the badges.
/// </summary>
public static class PlayerArt
{
    private static readonly string[] Characters =
        ["cat", "otter", "panda", "frog", "rabbit", "bear", "owl", "wolf", "badger", "ginger-cat"];

    /// <summary>
    ///     Gets the character of a player; the same player always has the same one.
    /// </summary>
    /// <param name="profileId">The player profile ID.</param>
    /// <returns>The path under wwwroot, for <c>Assets[…]</c>.</returns>
    public static string Character(Guid profileId)
    {
        // The start of a version 7 GUID is the time; its last bytes are random.
        return $"img/players/{Characters[profileId.ToByteArray()[15] % Characters.Length]}.webp";
    }

    /// <summary>
    ///     Gets the picture, name and color of a badge and how to earn it.
    /// </summary>
    /// <param name="kind">The badge.</param>
    /// <returns>The look.</returns>
    public static BadgeLook Badge(BadgeKind kind) => kind switch
    {
        BadgeKind.Veteran => new("img/badges/veteran.webp", "Stálice", $"{PlayerBadge.VeteranOrders} dokončených objednávek", "#ffc93a"),
        BadgeKind.Beloved => new("img/badges/beloved.webp", "Srdcař", "aspoň polovina lidí se vrátila", "#ff3d74"),
        BadgeKind.Star => new("img/badges/star.webp", "Hvězda", "hodnocení 4,8 a víc", "#b45cff"),
        BadgeKind.Reliable => new("img/badges/reliable.webp", "Jistota", $"{PlayerBadge.ReliableOrders} objednávek bez zklamání", "#2fb4ff"),
        BadgeKind.OnFire => new("img/badges/on-fire.webp", "V ráži", $"{PlayerBadge.OnFireOrders} objednávek za týden", "#ff7a2b"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}

/// <summary>
///     How a badge looks.
/// </summary>
/// <param name="Image">The path under wwwroot, for <c>Assets[…]</c>.</param>
/// <param name="Name">The Czech name.</param>
/// <param name="HowTo">What it takes to earn it.</param>
/// <param name="Color">The CSS color of its glow and progress bar.</param>
public sealed record BadgeLook(string Image, string Name, string HowTo, string Color);
