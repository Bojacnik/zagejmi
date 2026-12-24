using System;

using Xunit;

using Zagejmi.Api.Services;
using Zagejmi.Application.Profiles.GetPlayerDetail;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Tests;

/// <summary>
///     What a shared link to a player shows (browser tab, Discord preview).
/// </summary>
public sealed class PlayerSharingTests
{
    [Fact]
    public void Names_the_player_the_main_game_and_the_lowest_price()
    {
        PlayerDetail player = Player(
            "Supportka do LoL.",
            Service("league-of-legends", 150),
            Service("league-of-legends", 90),
            Service("valorant", 20, isAvailable: false));

        Assert.Equal("LucyFrost · League of Legends", PlayerSharing.Title(player));
        Assert.Equal("Od 90 Goinů / hodina. Supportka do LoL.", PlayerSharing.Description(player));
    }

    [Fact]
    public void Works_without_services_and_description_and_shortens_long_texts()
    {
        Assert.Equal("LucyFrost", PlayerSharing.Title(Player(null)));
        Assert.Equal("Profil na Zagejmi.", PlayerSharing.Description(Player("  ")));

        string description = PlayerSharing.Description(Player(new string('a', 500) + "\nkonec"));
        Assert.Equal(PlayerSharing.DescriptionMaxLength, description.Length);
        Assert.EndsWith("…", description, StringComparison.Ordinal);
    }

    [Fact]
    public void Preview_images_have_a_full_address()
    {
        Guid image = Guid.CreateVersion7();
        Assert.Equal($"https://zagejmi.cz/images/{image}", PlayerSharing.ImageUrl("https://zagejmi.cz/", image));
        Assert.Null(PlayerSharing.ImageUrl("https://zagejmi.cz", null));
        Assert.Null(PlayerSharing.ImageUrl(null, image));
    }

    private static PlayerDetail Player(string? description, params PlayerServiceItem[] services)
    {
        return new PlayerDetail(
            Guid.CreateVersion7(), "LucyFrost", description, DateTimeOffset.UnixEpoch, GrammaticalGender.Feminine, null, null, services);
    }

    private static PlayerServiceItem Service(string game, long price, bool isAvailable = true)
    {
        return new PlayerServiceItem(
            Guid.CreateVersion7(), "Duo", string.Empty, price, "/ hodina", null, game, null, PlayStyles.Both, null, isAvailable);
    }
}
