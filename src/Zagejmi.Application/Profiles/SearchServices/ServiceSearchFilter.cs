using System;
using System.Collections.Generic;
using System.Linq;

using Zagejmi.Domain.Games;
using Zagejmi.Domain.Profiles.Players;

namespace Zagejmi.Application.Profiles.SearchServices;

/// <summary>
///     A validated service search, ready for the repository.
/// </summary>
/// <param name="Search">Trimmed text to look for in the service name or player name, or <see langword="null" />.</param>
/// <param name="GameKey">The game key, or <see langword="null" /> for any game.</param>
/// <param name="RankKeys">The rank keys that match, or <see langword="null" /> for any rank (including none).</param>
/// <param name="PlayStyles">Match services offering any of these styles; <see cref="PlayStyles.None" /> for any.</param>
/// <param name="Gender">Only services of players in this gender group, or <see langword="null" /> for everyone.</param>
/// <param name="WithoutGame">Only services that are not tied to a game.</param>
/// <param name="PlayerIds">In the player catalog, only these players, or <see langword="null" /> for all.</param>
public sealed record ServiceSearchFilter(
    string? Search,
    string? GameKey,
    IReadOnlyCollection<string>? RankKeys,
    PlayStyles PlayStyles,
    GenderGroup? Gender = null,
    bool WithoutGame = false,
    IReadOnlyCollection<Guid>? PlayerIds = null)
{
    /// <summary>
    ///     Gets a value indicating whether the game, rank or play style narrows the services.
    /// </summary>
    public bool NarrowsServices =>
        this.WithoutGame || this.GameKey is not null || this.RankKeys is not null || this.PlayStyles != PlayStyles.None;

    /// <summary>
    ///     Gets whether an available service has the wanted game, rank and play style (the text is not considered).
    /// </summary>
    /// <param name="service">The service.</param>
    /// <returns><see langword="true" /> when it matches.</returns>
    public bool Matches(PlayerService service)
    {
        ArgumentNullException.ThrowIfNull(service);
        return service.IsAvailable
               && (!this.WithoutGame || service.GameKey is null)
               && (this.GameKey is null || service.GameKey == this.GameKey)
               && (this.RankKeys is null || (service.RankKey is not null && this.RankKeys.Contains(service.RankKey)))
               && (this.PlayStyles == PlayStyles.None || (service.PlayStyles & this.PlayStyles) != PlayStyles.None);
    }
}
