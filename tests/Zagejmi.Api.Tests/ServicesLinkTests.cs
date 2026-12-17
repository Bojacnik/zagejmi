using Xunit;

using Zagejmi.Api.Services;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The home page search opens Služby with the search text and game in the address; Služby reads them back.
/// </summary>
public sealed class ServicesLinkTests
{
    [Fact]
    public void Without_a_search_it_is_the_plain_services_page()
    {
        Assert.Equal("/services", ServicesLink.For(null, null));
        Assert.Equal("/services", ServicesLink.For("   ", string.Empty));
    }

    [Fact]
    public void Search_text_is_trimmed_and_escaped()
    {
        Assert.Equal("/services?q=duo%20%26%20chill", ServicesLink.For("  duo & chill ", null));
    }

    [Fact]
    public void A_known_game_is_kept()
    {
        Assert.Equal("/services?game=valorant", ServicesLink.For(null, "valorant"));
        Assert.Equal("/services?q=coach&game=valorant", ServicesLink.For("coach", "valorant"));
    }

    [Fact]
    public void An_unknown_game_is_dropped()
    {
        Assert.Equal("/services", ServicesLink.For(null, "not-a-game"));
        Assert.Null(ServicesLink.KnownGame("not-a-game"));
        Assert.Null(ServicesLink.KnownGame(null));
        Assert.Equal("valorant", ServicesLink.KnownGame("valorant"));
    }

    [Fact]
    public void The_link_opens_a_page()
    {
        Assert.True(RouteCheck.PageExists(ServicesLink.For("x", "valorant")));
    }
}
