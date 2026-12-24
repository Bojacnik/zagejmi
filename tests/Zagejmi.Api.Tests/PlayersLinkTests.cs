using System;

using Xunit;

using Zagejmi.Api.Services;
using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.SearchPlayers;
using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The catalog's filters live in the address, also while a player is open.
/// </summary>
public sealed class PlayersLinkTests
{
    private static readonly Guid Player = Guid.Parse("0195c3a4-0000-7000-8000-000000000000");

    [Fact]
    public void Filters_are_kept_with_and_without_a_player()
    {
        PlayersFilter all = new("valorant", "gold", PlayStyles.Casual, GenderGroup.Women, PlayerSort.Cheapest);

        Assert.Equal("/", PlayersLink.For(new PlayersFilter()));
        Assert.Equal("/?game=valorant&rank=gold&style=casual&gender=Women&sort=cheapest", PlayersLink.For(all));
        Assert.Equal($"/players/{Player}?game=valorant", PlayersLink.For(new PlayersFilter("valorant"), Player));
        Assert.Equal("/?q=du%26o", PlayersLink.For(new PlayersFilter(), search: " du&o "));
        Assert.True(RouteCheck.PageExists(PlayersLink.For(all, Player)));
        Assert.Equal(all, PlayersLink.Parse("valorant", "gold", "casual", "women", "cheapest"));
    }

    [Fact]
    public void Unknown_values_are_ignored()
    {
        Assert.Equal(new PlayersFilter(), PlayersLink.Parse(null));
        Assert.Equal(new PlayersFilter(), PlayersLink.Parse("not-a-game", "gold", "both", "All", "random"));
        Assert.Equal(new PlayersFilter(), PlayersLink.Parse(null, null, "42", "42", "42"));

        // Ranks belong to a game; a rank left over from another one is dropped.
        Assert.Equal(new PlayersFilter("minecraft"), PlayersLink.Parse("minecraft", "gold"));
        Assert.Equal("/", PlayersLink.For(new PlayersFilter("not-a-game", "gold")));
    }
}
