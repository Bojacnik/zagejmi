using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     A payout as an admin sees it.
/// </summary>
/// <param name="Payout">The payout.</param>
/// <param name="PlayerName">The player's display name.</param>
/// <param name="Account">
///     Where to send the money; only for the admin who is sending it, <see langword="null" /> also when it cannot be read.
/// </param>
/// <param name="OtherAdmin">The name of another admin who is sending it, or <see langword="null" />.</param>
public sealed record AdminPayoutView(Payout Payout, string PlayerName, PayoutAccount? Account, string? OtherAdmin = null);

/// <summary>
///     Lists the payouts waiting for an admin.
/// </summary>
public sealed class GetOpenPayoutsHandler : IHandlerRequest<Guid, Result<IReadOnlyList<AdminPayoutView>>>
{
    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IPayoutRepository payoutRepository;
    private readonly IPayoutAccountProtector protector;
    private readonly AdminOptions admins;

    /// <summary>
    ///     Initializes a new instance of the <see cref="GetOpenPayoutsHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="protector">Decrypts the accounts.</param>
    /// <param name="admins">Who the admins are.</param>
    public GetOpenPayoutsHandler(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IPayoutRepository payoutRepository,
        IPayoutAccountProtector protector,
        IOptions<AdminOptions> admins)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.payoutRepository = payoutRepository;
        this.protector = protector;
        this.admins = admins.Value;
    }

    /// <summary>
    ///     Gets the open payouts, oldest first.
    /// </summary>
    /// <param name="request">The signed-in user's ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The payouts, or a failure when the user is not an admin.</returns>
    public async Task<Result<IReadOnlyList<AdminPayoutView>>> Handle(Guid request, CancellationToken cancellationToken = default)
    {
        User? user = await this.userRepository.GetByIdAsync(request, cancellationToken);
        if (user is null || !this.admins.IsAdmin(user))
        {
            return Result<IReadOnlyList<AdminPayoutView>>.Failure(PayoutErrors.AdminRequired);
        }

        IReadOnlyList<Payout> payouts = await this.payoutRepository.GetOpenAsync(cancellationToken);
        IReadOnlyDictionary<Guid, ProfileCard> cards = await this.profileRepository.GetProfileCardsAsync(
            [.. payouts.Select(p => p.PlayerProfileId).Distinct()], cancellationToken);
        Dictionary<Guid, string> otherAdmins = [];
        foreach (Guid id in payouts
                     .Where(p => p.Status == PayoutStatus.Sending && p.HandledByUserId != user.Id)
                     .Select(p => p.HandledByUserId.GetValueOrDefault())
                     .Distinct())
        {
            otherAdmins[id] = (await this.userRepository.GetByIdAsync(id, cancellationToken))?.AuthCredentials.UserName
                              ?? "jiný administrátor";
        }

        return Result<IReadOnlyList<AdminPayoutView>>.Success([.. payouts.Select(View)]);

        AdminPayoutView View(Payout payout)
        {
            string player = (cards.GetValueOrDefault(payout.PlayerProfileId) ?? ProfileCard.Deleted(payout.PlayerProfileId)).DisplayName;
            if (payout.Status != PayoutStatus.Sending)
            {
                return new AdminPayoutView(payout, player, null);
            }

            if (payout.HandledByUserId != user.Id)
            {
                return new AdminPayoutView(payout, player, null, otherAdmins[payout.HandledByUserId.GetValueOrDefault()]);
            }

            PayoutAccount? account = payout.ProtectedAccount is { } stored ? this.protector.Unprotect(stored) : null;
            return new AdminPayoutView(payout, player, account);
        }
    }
}
