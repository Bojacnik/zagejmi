using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Profiles.Badges;
using Zagejmi.Application.Profiles.Reviews;
using Zagejmi.Application.Profiles.Reviews.Abstractions;
using Zagejmi.Application.Profiles.SearchServices;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Shared;

namespace Zagejmi.Application.Profiles.SearchPlayers;

/// <summary>
///     Lists players for the catalog, filtered by text, gender and by what their services offer.
/// </summary>
public sealed class SearchPlayersHandler : IHandlerRequest<SearchPlayersQuery, Result<PagedResult<PlayerListItem>>>
{
    private readonly IProfileRepository profileRepository;
    private readonly IPlayerReviewRepository reviewRepository;
    private readonly IOrderRepository orderRepository;
    private readonly ReviewOptions reviewOptions;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SearchPlayersHandler" /> class.
    /// </summary>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="reviewRepository">The recommendation repository (average ratings on the cards).</param>
    /// <param name="orderRepository">The order repository (completed orders on the cards).</param>
    /// <param name="reviewOptions">When an average is shown.</param>
    /// <param name="clock">The clock (recent orders for the badges).</param>
    public SearchPlayersHandler(
        IProfileRepository profileRepository,
        IPlayerReviewRepository reviewRepository,
        IOrderRepository orderRepository,
        IOptions<ReviewOptions> reviewOptions,
        TimeProvider clock)
    {
        this.profileRepository = profileRepository;
        this.reviewRepository = reviewRepository;
        this.orderRepository = orderRepository;
        this.reviewOptions = reviewOptions.Value;
        this.clock = clock;
    }

    /// <summary>
    ///     Returns one page of players.
    /// </summary>
    /// <param name="request">The query.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The players on the requested page.</returns>
    public async Task<Result<PagedResult<PlayerListItem>>> Handle(
        SearchPlayersQuery request,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(request.Sort))
        {
            return Result<PagedResult<PlayerListItem>>.Failure(ErrorDetail.Validation("Players.Sort", "Neznámé řazení."));
        }

        // A player matches through their services, so the filters are the same as in the service search.
        Result<ServiceSearchFilter> validated = SearchServicesHandler.ToFilter(new SearchServicesQuery
        {
            Search = request.Search,
            Gender = request.Gender,
            GameKey = request.GameKey,
            MinRankKey = request.MinRankKey,
            PlayStyles = request.PlayStyles,
        });
        if (validated.IsFailure)
        {
            return Result<PagedResult<PlayerListItem>>.Failure(validated.Error!);
        }

        ServiceSearchFilter filter = validated.Value with { PlayerIds = request.ProfileIds };
        int page = Math.Max(1, request.Page);
        int pageSize = Math.Clamp(request.PageSize, 1, SearchPlayersQuery.MaxPageSize);

        PagedResult<PlayerProfile> players = await this.profileRepository.SearchPlayersAsync(
            filter,
            request.Sort,
            (page - 1) * pageSize,
            pageSize,
            cancellationToken);

        IReadOnlyDictionary<Guid, RatingSummary> ratings = players.Items.Count == 0
            ? new Dictionary<Guid, RatingSummary>()
            : await this.reviewRepository.GetSummariesAsync(players.Items.Select(p => p.Id).ToList(), cancellationToken);

        IReadOnlyDictionary<Guid, PlayerOrderStats> orders = players.Items.Count == 0
            ? new Dictionary<Guid, PlayerOrderStats>()
            : await this.orderRepository.GetPlayerStatsAsync(
                players.Items.Select(p => p.Id).ToList(),
                this.clock.GetUtcNow() - PlayerBadge.RecentPeriod,
                cancellationToken);

        ILookup<Guid, PlayerService> services = (players.Items.Count == 0
                ? []
                : await this.profileRepository.GetAvailableServicesAsync(players.Items.Select(p => p.Id).ToList(), cancellationToken))
            .ToLookup(s => s.PlayerProfileId);

        return new PagedResult<PlayerListItem>(
            players.Items
                .Select(p =>
                {
                    RatingSummary? rating = this.reviewOptions.Visible(ratings.GetValueOrDefault(p.Id));
                    PlayerOrderStats stats = orders.GetValueOrDefault(p.Id, PlayerOrderStats.None);
                    return new PlayerListItem(
                        p.Id,
                        p.DisplayName,
                        p.Description,
                        p.CreatedAt,
                        p.CardProfilePicture,
                        rating,
                        PlayerOffer.From(services[p.Id].Where(filter.Matches), filter.GameKey, request.Sort != PlayerSort.Recommended),
                        stats.Completed,
                        [.. PlayerBadge.For(stats, rating).Where(b => b.IsEarned).Select(b => b.Kind)]);
                })
                .ToList(),
            players.TotalCount);
    }
}
