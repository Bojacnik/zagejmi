using System;
using System.Collections.Generic;

using Zagejmi.Application.Orders;
using Zagejmi.Application.Profiles.Reviews;

namespace Zagejmi.Application.Profiles.Badges;

/// <summary>
///     The badges a player can earn. They are never given by hand or sold.
/// </summary>
public enum BadgeKind
{
    /// <summary>Many completed orders.</summary>
    Veteran,

    /// <summary>Customers come back.</summary>
    Beloved,

    /// <summary>Excellent rating.</summary>
    Star,

    /// <summary>A long run of orders without letting anyone down.</summary>
    Reliable,

    /// <summary>Many orders in the last week.</summary>
    OnFire,
}

/// <summary>
///     A badge and how close the player is to it.
/// </summary>
/// <param name="Kind">The badge.</param>
/// <param name="Progress">From 0 to 1; at 1 the badge is earned.</param>
public sealed record PlayerBadge(BadgeKind Kind, double Progress)
{
    /// <summary>Completed orders needed for <see cref="BadgeKind.Veteran" />.</summary>
    public const int VeteranOrders = 50;

    /// <summary>Customers needed before their share says anything (<see cref="BadgeKind.Beloved" />).</summary>
    public const int BelovedCustomers = 5;

    /// <summary>Share of customers who came back needed for <see cref="BadgeKind.Beloved" />.</summary>
    public const double BelovedShare = 0.5;

    /// <summary>Average rating needed for <see cref="BadgeKind.Star" />.</summary>
    public const double StarRating = 4.8;

    /// <summary>Recommendations needed for <see cref="BadgeKind.Star" />.</summary>
    public const int StarRecommendations = 10;

    /// <summary>Orders in a row needed for <see cref="BadgeKind.Reliable" />.</summary>
    public const int ReliableOrders = 20;

    /// <summary>Orders in <see cref="RecentPeriod" /> needed for <see cref="BadgeKind.OnFire" />.</summary>
    public const int OnFireOrders = 5;

    /// <summary>
    ///     Gets how long an order counts as recent.
    /// </summary>
    public static TimeSpan RecentPeriod { get; } = TimeSpan.FromDays(7);

    /// <summary>
    ///     Gets a value indicating whether the player has the badge.
    /// </summary>
    public bool IsEarned => this.Progress >= 1;

    /// <summary>
    ///     Works out all badges of a player.
    /// </summary>
    /// <param name="stats">The player's orders.</param>
    /// <param name="rating">The player's rating, or <see langword="null" /> while it is not shown.</param>
    /// <returns>Every badge in display order, earned or not.</returns>
    public static IReadOnlyList<PlayerBadge> For(PlayerOrderStats stats, RatingSummary? rating)
    {
        ArgumentNullException.ThrowIfNull(stats);

        double returning = stats.Customers == 0 ? 0 : (double)stats.ReturningCustomers / stats.Customers;
        return
        [
            Of(BadgeKind.Veteran, stats.Completed, VeteranOrders),
            new(BadgeKind.Beloved, Both(Share(stats.Customers, BelovedCustomers), Share(returning, BelovedShare))),
            new(BadgeKind.Star, rating is null ? 0 : Both(Share(rating.Count, StarRecommendations), Share(rating.Average, StarRating))),
            Of(BadgeKind.Reliable, stats.Streak, ReliableOrders),
            Of(BadgeKind.OnFire, stats.Recent, OnFireOrders),
        ];
    }

    private static PlayerBadge Of(BadgeKind kind, int have, int needed) => new(kind, Share(have, needed));

    private static double Share(double have, double needed) => Math.Clamp(have / needed, 0, 1);

    private static double Both(double first, double second) => Math.Min(first, second);
}
