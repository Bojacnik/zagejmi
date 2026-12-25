using System.Linq;

using Xunit;

using Zagejmi.Application.Orders;
using Zagejmi.Application.Profiles.Badges;
using Zagejmi.Application.Profiles.Reviews;

namespace Zagejmi.Application.Tests;

/// <summary>
///     When players earn their badges.
/// </summary>
public sealed class PlayerBadgeTests
{
    [Fact]
    public void A_new_player_sees_every_badge_and_has_none()
    {
        Assert.Equal(
            [BadgeKind.Veteran, BadgeKind.Beloved, BadgeKind.Star, BadgeKind.Reliable, BadgeKind.OnFire],
            PlayerBadge.For(PlayerOrderStats.None, null).Where(b => b.Progress == 0).Select(b => b.Kind));
    }

    [Theory]
    [InlineData(BadgeKind.Veteran, 50, 0, 0, 0, 0)]
    [InlineData(BadgeKind.Beloved, 0, 6, 3, 0, 0)]
    [InlineData(BadgeKind.OnFire, 0, 0, 0, 5, 0)]
    [InlineData(BadgeKind.Reliable, 0, 0, 0, 0, 20)]
    public void Orders_earn_exactly_the_badge_they_stand_for(
        BadgeKind expected, int completed, int customers, int returning, int recent, int streak)
    {
        PlayerOrderStats stats = new(completed, customers, returning, recent, streak);

        Assert.Equal([expected], PlayerBadge.For(stats, null).Where(b => b.IsEarned).Select(b => b.Kind));
    }

    [Theory]
    [InlineData(4.8, 10, true)]
    [InlineData(4.79, 100, false)]
    [InlineData(5.0, 9, false)]
    public void A_star_needs_a_high_rating_from_enough_people(double average, int count, bool earned)
    {
        PlayerBadge star = PlayerBadge.For(PlayerOrderStats.None, new RatingSummary(average, count)).Single(b => b.Kind == BadgeKind.Star);

        Assert.Equal(earned, star.IsEarned);
    }

    [Fact]
    public void One_loyal_customer_is_not_enough_to_be_beloved()
    {
        PlayerBadge beloved = PlayerBadge.For(new PlayerOrderStats(8, 1, 1, 0, 0), null).Single(b => b.Kind == BadgeKind.Beloved);

        Assert.Equal(0.2, beloved.Progress, 3);
    }
}
