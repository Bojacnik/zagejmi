using System;
using System.Linq;

using Xunit;

using Zagejmi.Api.Services;
using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The background of cards without a photo.
/// </summary>
public sealed class GameArtTests
{
    [Fact]
    public void Every_game_in_the_catalog_has_its_own_look()
    {
        string[] styles = [.. GameCatalog.All.Select(g => GameArt.Style(g.Key))];

        Assert.Equal(styles.Length, styles.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(GameArt.Style(null), styles);
        Assert.Equal(GameArt.Style(null), GameArt.Style("not-a-game"));
    }
}
