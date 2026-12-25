using System;
using System.Collections.Generic;

using Zagejmi.Application.Profiles.Badges;
using Zagejmi.Application.Profiles.Reviews;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Games;

namespace Zagejmi.Application.Profiles.GetPlayerDetail;

/// <summary>
///     Public detail of a player, shown on the player's page.
/// </summary>
/// <param name="ProfileId">The player profile ID.</param>
/// <param name="DisplayName">The public display name.</param>
/// <param name="Description">The public description, if any.</param>
/// <param name="CreatedAt">When the player profile was created.</param>
/// <param name="GrammaticalGender">How to address the player (Hráč vs. Hráčka).</param>
/// <param name="ProfileImageId">The profile picture (logo), if any.</param>
/// <param name="BannerImageId">The banner, if any.</param>
/// <param name="Services">The services the player offers.</param>
/// <param name="CompletedOrders">How many completed orders the player has provided.</param>
/// <param name="Rating">The average of the player's recommendations, once there are enough of them to show.</param>
/// <param name="Badges">All badges and how close the player is to each.</param>
public sealed record PlayerDetail(
    Guid ProfileId,
    string DisplayName,
    string? Description,
    DateTimeOffset CreatedAt,
    GrammaticalGender GrammaticalGender,
    Guid? ProfileImageId,
    Guid? BannerImageId,
    IReadOnlyList<PlayerServiceItem> Services,
    int CompletedOrders = 0,
    RatingSummary? Rating = null,
    IReadOnlyList<PlayerBadge>? Badges = null);

/// <summary>
///     A service offered by a player.
/// </summary>
/// <param name="ServiceId">The service ID.</param>
/// <param name="Name">The service name.</param>
/// <param name="Description">What the service includes.</param>
/// <param name="Price">The price in Goins.</param>
/// <param name="PriceUnit">What the price is for, e.g. "/ hodina".</param>
/// <param name="Category">Optional category (e.g. "Koučink").</param>
/// <param name="GameKey">The game key, or <see langword="null" /> when the service is not tied to a game.</param>
/// <param name="RankKey">The player's rank in the game, or <see langword="null" />.</param>
/// <param name="PlayStyles">Competitive, casual or both (<see cref="PlayStyles.None" /> without a game).</param>
/// <param name="ImageId">The service image, if any.</param>
/// <param name="IsAvailable">Whether the service can be ordered right now.</param>
/// <param name="Rating">The average of the service's reviews, once it has enough of them to show.</param>
public sealed record PlayerServiceItem(
    Guid ServiceId,
    string Name,
    string Description,
    long Price,
    string? PriceUnit,
    string? Category,
    string? GameKey,
    string? RankKey,
    PlayStyles PlayStyles,
    Guid? ImageId,
    bool IsAvailable,
    RatingSummary? Rating = null);
