using System;

using Xunit;

using Zagejmi.Api.Services;
using Zagejmi.Application.Profiles;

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
        Assert.Equal("/", PlayersLink.For(null, null));
        Assert.Equal("/?game=valorant&gender=Women", PlayersLink.For("valorant", GenderGroup.Women));
        Assert.Equal($"/players/{Player}?game=valorant", PlayersLink.For("valorant", null, Player));
        Assert.True(RouteCheck.PageExists(PlayersLink.For("valorant", null, Player)));
    }

    [Fact]
    public void Unknown_values_are_ignored()
    {
        Assert.Equal("/", PlayersLink.For("not-a-game", null));
        Assert.Equal(GenderGroup.Men, PlayersLink.Group("men"));
        Assert.Null(PlayersLink.Group("All"));
        Assert.Null(PlayersLink.Group("42"));
        Assert.Null(PlayersLink.Group(null));
    }
}
