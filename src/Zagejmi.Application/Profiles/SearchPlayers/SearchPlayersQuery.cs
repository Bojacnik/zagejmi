using System;
using System.Collections.Generic;

using Zagejmi.Domain.Games;

namespace Zagejmi.Application.Profiles.SearchPlayers;

/// <summary>
///     Represents a query for the public player catalog (the home page).
/// </summary>
public sealed class SearchPlayersQuery
{
    /// <summary>
    ///     The largest page size a caller may request.
    /// </summary>
    public const int MaxPageSize = 100;

    /// <summary>
    ///     Gets the optional text to look for in the display name or the name of a matching service (case-insensitive).
    /// </summary>
    public string? Search { get; init; }

    /// <summary>
    ///     Gets the gender group to list, or <see langword="null" /> for everyone (the combined list).
    /// </summary>
    public GenderGroup? Gender { get; init; }

    /// <summary>
    ///     Gets the <see cref="Zagejmi.Domain.Games.GameCatalog" /> key of a game the player must offer, or
    ///     <see langword="null" /> for any.
    /// </summary>
    public string? GameKey { get; init; }

    /// <summary>
    ///     Gets the lowest rank the player must offer in that game, or <see langword="null" /> for any. Ignored without a game.
    /// </summary>
    public string? MinRankKey { get; init; }

    /// <summary>
    ///     Gets the play styles, one of which a service must offer; <see cref="PlayStyles.None" /> for any. The game, rank
    ///     and style must all match the same service.
    /// </summary>
    public PlayStyles PlayStyles { get; init; }

    /// <summary>
    ///     Gets the only players to list (a visitor's party), or <see langword="null" /> for all.
    /// </summary>
    public IReadOnlyCollection<Guid>? ProfileIds { get; init; }

    /// <summary>
    ///     Gets the order.
    /// </summary>
    public PlayerSort Sort { get; init; }

    /// <summary>
    ///     Gets the 1-based page number.
    /// </summary>
    public int Page { get; init; } = 1;

    /// <summary>
    ///     Gets the number of players per page (at most <see cref="MaxPageSize" />).
    /// </summary>
    public int PageSize { get; init; } = 48;
}
