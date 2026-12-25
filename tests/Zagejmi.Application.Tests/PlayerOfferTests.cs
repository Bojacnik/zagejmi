using System;

using Xunit;

using Zagejmi.Application.Profiles.SearchPlayers;
using Zagejmi.Domain.Profiles.Players;

namespace Zagejmi.Application.Tests;

/// <summary>
///     The game, rank and price on a player's card.
/// </summary>
public sealed class PlayerOfferTests
{
    [Fact]
    public void Shows_the_game_with_most_services_its_highest_rank_and_lowest_price()
    {
        PlayerOffer? offer = PlayerOffer.From(
            [
                Service("league-of-legends", "challenger", 10, 1),
                Service("valorant", "gold", 200, 2, "/ hodina"),
                Service("valorant", "diamond", 150, 3, "/ zápas"),
            ],
            null);

        Assert.Equal(new PlayerOffer("valorant", "diamond", 150, "/ zápas", IsFrom: true), offer);
    }

    [Fact]
    public void On_a_tie_the_game_offered_first_wins()
    {
        PlayerOffer? offer = PlayerOffer.From([Service("valorant", null, 5, 2), Service("dota-2", null, 9, 1)], null);

        Assert.Equal(new PlayerOffer("dota-2", null, 9, null, IsFrom: false), offer);
    }

    [Fact]
    public void The_filtered_game_wins()
    {
        PlayerOffer? offer = PlayerOffer.From(
            [Service("valorant", null, 5, 1), Service("valorant", null, 5, 2), Service("dota-2", "legend", 9, 3)],
            "dota-2");

        Assert.Equal(new PlayerOffer("dota-2", "legend", 9, null, IsFrom: false), offer);
    }

    [Fact]
    public void Services_without_a_game_still_have_a_price()
    {
        Assert.Equal(new PlayerOffer(null, null, 30, null, IsFrom: false), PlayerOffer.From([Service(null, null, 30, 1)], null));
    }

    [Fact]
    public void A_list_sorted_by_price_shows_the_cheapest_service()
    {
        PlayerService[] services =
        [
            Service("league-of-legends", "gold", 150, 1),
            Service("league-of-legends", "gold", 200, 2),
            Service("valorant", "silver", 90, 3),
        ];

        Assert.Equal(150, PlayerOffer.From(services, null)!.Price);
        Assert.Equal(new PlayerOffer("valorant", "silver", 90, null, IsFrom: false), PlayerOffer.From(services, null, cheapestFirst: true));

        // A chat without a game can be the cheapest too.
        Assert.Equal(new PlayerOffer(null, null, 20, null, IsFrom: false), PlayerOffer.From([.. services, Service(null, null, 20, 4)], null, cheapestFirst: true));
    }

    [Fact]
    public void Unavailable_services_do_not_count()
    {
        Assert.Null(PlayerOffer.From([], null));
        Assert.Null(PlayerOffer.From([Service("valorant", "gold", 1, 1) with { IsAvailable = false }], null));
    }

    private static PlayerService Service(string? game, string? rank, long price, int minute, string? unit = null)
    {
        return new PlayerService
        {
            Id = Guid.NewGuid(),
            PlayerProfileId = Guid.Empty,
            GameKey = game,
            RankKey = rank,
            Price = price,
            PriceUnit = unit,
            CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(minute),
        };
    }
}
