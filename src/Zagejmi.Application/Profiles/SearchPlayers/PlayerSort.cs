namespace Zagejmi.Application.Profiles.SearchPlayers;

/// <summary>
///     The order of the player catalog. Players without an available service are always last.
/// </summary>
public enum PlayerSort
{
    /// <summary>
    ///     Most complete profiles first, then newest.
    /// </summary>
    Recommended,

    /// <summary>
    ///     Lowest "from" price first.
    /// </summary>
    Cheapest,

    /// <summary>
    ///     Highest "from" price first.
    /// </summary>
    MostExpensive,
}
