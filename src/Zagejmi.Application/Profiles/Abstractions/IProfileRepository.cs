using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Profiles.SearchPlayers;
using Zagejmi.Application.Profiles.SearchServices;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Profiles.Players;

namespace Zagejmi.Application.Profiles.Abstractions;

/// <summary>
///     Persists customer and player profiles. Every user owns exactly one customer profile and at most one player profile.
/// </summary>
public interface IProfileRepository
{
    /// <summary>
    ///     Gets the customer profile owned by the user.
    /// </summary>
    /// <param name="userId">The owning user identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The customer profile, or <see langword="null" /> when the user has none.</returns>
    Task<CustomerProfile?> GetCustomerByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the player profile owned by the user.
    /// </summary>
    /// <param name="userId">The owning user identifier.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The player profile, or <see langword="null" /> when the user has none.</returns>
    Task<PlayerProfile?> GetPlayerByUserIdAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets a player profile by its own ID.
    /// </summary>
    /// <param name="profileId">The player profile ID.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The player profile, or <see langword="null" /> when it does not exist or its owner deleted the account.</returns>
    Task<PlayerProfile?> GetPlayerByIdAsync(Guid profileId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Checks whether a profile display name is already taken by any customer or player profile.
    /// </summary>
    /// <param name="displayName">The display name to check.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true" /> when the name is taken.</returns>
    Task<bool> IsDisplayNameTakenAsync(string displayName, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the users with a customer or player profile of this name; upper and lower case do not matter.
    /// </summary>
    /// <param name="displayName">The whole display name.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The user IDs, each once.</returns>
    Task<IReadOnlyList<Guid>> GetOwnersByDisplayNameAsync(string displayName, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Adds a customer profile.
    /// </summary>
    /// <param name="profile">The profile to add.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    Task AddCustomerAsync(CustomerProfile profile, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Adds a player profile.
    /// </summary>
    /// <param name="profile">The profile to add.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    Task AddPlayerAsync(PlayerProfile profile, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Lists player profiles: those with an available service first, then most complete (see
    ///     <see cref="ProfileCompleteness" />), then newest, unless sorted by price.
    /// </summary>
    /// <param name="filter">
    ///     The validated filters. One available service must match the game, rank and play style together; the text is
    ///     looked for in the display name and in the names of those services.
    /// </param>
    /// <param name="sort">The order; prices are those of the matching services.</param>
    /// <param name="skip">How many players to skip.</param>
    /// <param name="take">How many players to return.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The page of matching players and how many match in total.</returns>
    Task<PagedResult<PlayerProfile>> SearchPlayersAsync(
        ServiceSearchFilter filter,
        PlayerSort sort,
        int skip,
        int take,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the available services of several players at once (for their cards).
    /// </summary>
    /// <param name="playerProfileIds">The player profile IDs.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The available services of those players, in no particular order.</returns>
    Task<IReadOnlyList<PlayerService>> GetAvailableServicesAsync(
        IReadOnlyCollection<Guid> playerProfileIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Lists available services of all players, most complete first (see <see cref="ProfileCompleteness" />), then
    ///     newest, with the player who offers each one.
    /// </summary>
    /// <param name="filter">The validated filters.</param>
    /// <param name="skip">How many services to skip.</param>
    /// <param name="take">How many services to return.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The page of matching services and how many match in total.</returns>
    Task<PagedResult<ServiceListItem>> SearchServicesAsync(
        ServiceSearchFilter filter,
        int skip,
        int take,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Saves changes to a customer profile (display name, picture).
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the profile is saved.</returns>
    Task UpdateCustomerAsync(CustomerProfile profile, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Saves changes to a player profile (display name, description, pictures).
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the profile is saved.</returns>
    Task UpdatePlayerAsync(PlayerProfile profile, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Lists the services of a player, oldest first.
    /// </summary>
    /// <param name="playerProfileId">The player profile ID.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The services.</returns>
    Task<IReadOnlyList<PlayerService>> GetPlayerServicesAsync(
        Guid playerProfileId,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Counts the services of a player.
    /// </summary>
    /// <param name="playerProfileId">The player profile ID.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of services.</returns>
    Task<int> CountPlayerServicesAsync(Guid playerProfileId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Stores a new player service.
    /// </summary>
    /// <param name="service">The service.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the service is stored.</returns>
    Task AddPlayerServiceAsync(PlayerService service, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets a player service by ID.
    /// </summary>
    /// <param name="serviceId">The service ID.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The service, or <see langword="null" /> when it does not exist.</returns>
    Task<PlayerService?> GetPlayerServiceAsync(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Saves changes to a player service.
    /// </summary>
    /// <param name="service">The service.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the service is saved.</returns>
    Task UpdatePlayerServiceAsync(PlayerService service, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Deletes a player service.
    /// </summary>
    /// <param name="serviceId">The service ID.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the service is deleted.</returns>
    Task DeletePlayerServiceAsync(Guid serviceId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the user a customer or player profile belongs to.
    /// </summary>
    /// <param name="profileId">The customer or player profile ID.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The user ID, or <see langword="null" /> when the profile does not exist.</returns>
    Task<Guid?> GetOwnerUserIdAsync(Guid profileId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the names and pictures of customer or player profiles. Unknown IDs are left out.
    /// </summary>
    /// <param name="profileIds">Customer and/or player profile IDs.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The cards keyed by profile ID.</returns>
    Task<IReadOnlyDictionary<Guid, ProfileCard>> GetProfileCardsAsync(
        IReadOnlyCollection<Guid> profileIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the prices of all services that can be ordered and are priced per the given unit.
    /// </summary>
    /// <param name="priceUnit">The price unit, exactly as stored.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The prices in Goins.</returns>
    Task<IReadOnlyList<long>> GetAvailablePricesAsync(string priceUnit, CancellationToken cancellationToken = default);
}
