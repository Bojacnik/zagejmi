using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

using Xunit;

using Zagejmi.Api.Services;
using Zagejmi.Application.Profiles.Badges;
using Zagejmi.Application.Profiles.SearchServices;
using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The pictures of games, players and badges.
/// </summary>
public sealed class GameArtTests
{
    [Fact]
    public void Every_game_in_the_catalog_has_its_own_picture_and_color()
    {
        string[] images = [.. GameCatalog.All.Select(g => GameArt.Image(g.Key))];
        string[] styles = [.. GameCatalog.All.Select(g => GameArt.Style(g.Key))];

        Assert.Equal(images.Length, images.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(styles.Length, styles.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(GameArt.Style(null), styles);
        Assert.Equal(GameArt.Style(null), GameArt.Style("not-a-game"));
        Assert.All([.. images, GameArt.AllGames, GameArt.Image(null), GameArt.Image("not-a-game"), GameArt.Image(SearchServicesQuery.NoGameKey)], AssertExists);
    }

    [Fact]
    public void A_player_keeps_the_same_character_and_all_characters_are_used()
    {
        Guid player = Guid.CreateVersion7();
        Assert.Equal(PlayerArt.Character(player), PlayerArt.Character(player));

        string[] characters = Enumerable.Range(0, 256)
            .Select(last => PlayerArt.Character(new Guid([.. new byte[15], (byte)last])))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(10, characters.Length);
        Assert.All(characters, AssertExists);
    }

    [Fact]
    public void Every_badge_has_a_picture_of_its_own()
    {
        string[] images = [.. Enum.GetValues<BadgeKind>().Select(k => PlayerArt.Badge(k).Image)];

        Assert.Equal(images.Length, images.Distinct(StringComparer.Ordinal).Count());
        Assert.All(images, AssertExists);
    }

    private static void AssertExists(string path) => Assert.True(File.Exists(Path.Combine(WebRoot(), path)), path);

    private static string WebRoot([CallerFilePath] string thisFile = "") =>
        Path.Combine(Path.GetDirectoryName(thisFile)!, "..", "..", "src", "Zagejmi.Api", "wwwroot");
}
