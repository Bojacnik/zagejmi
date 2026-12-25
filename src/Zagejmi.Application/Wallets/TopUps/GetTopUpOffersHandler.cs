using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Wallets.TopUps;

/// <summary>
///     One package of Goins on offer.
/// </summary>
/// <param name="Goins">The number of Goins.</param>
/// <param name="PriceCzk">The price in CZK.</param>
/// <param name="Hours">About how many hours of playing it pays for, or <see langword="null" /> when it cannot be said.</param>
public sealed record TopUpOffer(long Goins, long PriceCzk, long? Hours);

/// <summary>
///     Lists the packages of Goins, with what they are roughly good for at today's prices.
/// </summary>
public sealed class GetTopUpOffersHandler
{
    /// <summary>
    ///     The price unit of services paid by the hour, as the profile form saves it.
    /// </summary>
    public const string HourUnit = "/ hodina";

    // Fewer prices say nothing about what playing usually costs.
    private const int MinPrices = 3;

    private readonly IProfileRepository profileRepository;
    private readonly IPaymentGateway gateway;

    /// <summary>
    ///     Initializes a new instance of the <see cref="GetTopUpOffersHandler" /> class.
    /// </summary>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="gateway">The payment provider.</param>
    public GetTopUpOffersHandler(IProfileRepository profileRepository, IPaymentGateway gateway)
    {
        this.profileRepository = profileRepository;
        this.gateway = gateway;
    }

    /// <summary>
    ///     Picks the package to suggest: the smallest one that is enough, otherwise the biggest.
    /// </summary>
    /// <param name="missing">How many Goins the customer needs.</param>
    /// <returns>The number of Goins in the package.</returns>
    public static long Suggest(long missing)
    {
        long enough = TopUp.Packages.FirstOrDefault(p => p >= missing);
        return enough == 0 ? TopUp.Packages[^1] : enough;
    }

    /// <summary>
    ///     Lists the packages.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The packages, smallest first; none when buying is turned off.</returns>
    public async Task<IReadOnlyList<TopUpOffer>> Handle(CancellationToken cancellationToken = default)
    {
        if (!this.gateway.IsAvailable)
        {
            return [];
        }

        List<long> prices = [.. (await this.profileRepository.GetAvailablePricesAsync(HourUnit, cancellationToken)).Where(p => p > 0).Order()];
        long? hour = prices.Count < MinPrices ? null : prices[prices.Count / 2];
        return
        [
            .. TopUp.Packages.Select(goins => new TopUpOffer(
                goins,
                goins * TopUp.HalerePerGoin / 100,
                hour is { } price && goins >= price ? goins / price : null)),
        ];
    }
}
