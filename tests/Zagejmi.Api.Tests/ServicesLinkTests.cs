using Xunit;

using Zagejmi.Api.Services;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The home page search opens Služby with the search text and game in the address; Služby reads them back.
/// </summary>
public sealed class ServicesLinkTests
{
    [Fact]
    public void Only_a_game_from_the_catalog_is_known()
    {
        Assert.Null(ServicesLink.KnownGame("not-a-game"));
        Assert.Null(ServicesLink.KnownGame(null));
        Assert.Equal("valorant", ServicesLink.KnownGame("valorant"));
    }
}
