using System;
using System.Collections.Generic;

using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.SearchPlayers;
using Zagejmi.Application.Profiles.SearchServices;
using Zagejmi.Domain.Games;

namespace Zagejmi.Api.Services;

/// <summary>
///     The filters of the player catalog (the home page). They live in the address, so they can be shared and Back works.
/// </summary>
/// <param name="GameKey">
///     The <see cref="GameCatalog" /> key, <see cref="SearchServicesQuery.NoGameKey" /> for services without a game, or
///     <see langword="null" /> for everything.
/// </param>
/// <param name="RankKey">The lowest rank in that game, or <see langword="null" /> for any.</param>
/// <param name="Style">The play style, or <see cref="PlayStyles.None" /> for any.</param>
/// <param name="Gender">The gender group, or <see langword="null" /> for everyone.</param>
/// <param name="Sort">The order.</param>
/// <param name="Party">Only the players in the visitor's party (<see cref="VisitorMemory" />).</param>
public sealed record PlayersFilter(
    string? GameKey = null,
    string? RankKey = null,
    PlayStyles Style = PlayStyles.None,
    GenderGroup? Gender = null,
    PlayerSort Sort = PlayerSort.Recommended,
    bool Party = false)
{
    /// <summary>
    ///     Gets a value indicating whether only services without a game are wanted.
    /// </summary>
    public bool WithoutGame => this.GameKey == SearchServicesQuery.NoGameKey;
}

/// <summary>
///     Reads and builds addresses of the player catalog, such as
///     <c>/?game=valorant&amp;rank=gold&amp;style=casual&amp;gender=Women&amp;sort=cheapest</c>.
/// </summary>
public static class PlayersLink
{
    /// <summary>
    ///     Reads the filters from the address. Missing and unknown values mean no filter.
    /// </summary>
    /// <param name="game">The game key.</param>
    /// <param name="rank">The rank key; ignored unless the game has it.</param>
    /// <param name="style">The play style.</param>
    /// <param name="gender">The gender group.</param>
    /// <param name="sort">The order.</param>
    /// <param name="party"><c>1</c> for the visitor's party only.</param>
    /// <returns>The filters.</returns>
    public static PlayersFilter Parse(string? game, string? rank = null, string? style = null, string? gender = null, string? sort = null, string? party = null)
    {
        Game? known = GameCatalog.Find(game);
        bool withoutGame = game == SearchServicesQuery.NoGameKey;

        // Without a game there is no play style to choose either.
        PlayStyles playStyle = withoutGame ? PlayStyles.None : Known<PlayStyles>(style) ?? PlayStyles.None;
        return new PlayersFilter(
            withoutGame ? game : known?.Key,
            known?.FindRank(rank)?.Key,
            playStyle is PlayStyles.Competitive or PlayStyles.Casual ? playStyle : PlayStyles.None,
            Known<GenderGroup>(gender),
            Known<PlayerSort>(sort) ?? PlayerSort.Recommended,
            party == "1");
    }

    /// <summary>
    ///     Builds the catalog address, or a player's address that keeps the filters for the way back.
    /// </summary>
    /// <param name="filter">The filters.</param>
    /// <param name="playerId">The player to open, or <see langword="null" /> for the catalog.</param>
    /// <param name="search">The search text, or <see langword="null" />.</param>
    /// <returns>The address.</returns>
    public static string For(PlayersFilter filter, Guid? playerId = null, string? search = null)
    {
        ArgumentNullException.ThrowIfNull(filter);
        List<string> parts = [];
        if (GameCatalog.Find(filter.GameKey) is { } game)
        {
            parts.Add($"game={game.Key}");
            if (game.FindRank(filter.RankKey) is { } rank)
            {
                parts.Add($"rank={rank.Key}");
            }
        }

        if (filter.WithoutGame)
        {
            parts.Add($"game={SearchServicesQuery.NoGameKey}");
        }
        else if (filter.Style != PlayStyles.None)
        {
            parts.Add($"style={filter.Style.ToString().ToLowerInvariant()}");
        }

        if (filter.Gender is { } group)
        {
            parts.Add($"gender={group}");
        }

        if (filter.Sort != PlayerSort.Recommended)
        {
            parts.Add($"sort={filter.Sort.ToString().ToLowerInvariant()}");
        }

        if (filter.Party)
        {
            parts.Add("party=1");
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            parts.Add($"q={Uri.EscapeDataString(search.Trim())}");
        }

        string path = playerId is { } id ? $"/players/{id}" : "/";
        return parts.Count == 0 ? path : $"{path}?{string.Join('&', parts)}";
    }

    private static T? Known<T>(string? value)
        where T : struct, Enum
    {
        return Enum.TryParse(value, ignoreCase: true, out T parsed) && Enum.IsDefined(parsed) ? parsed : null;
    }
}
