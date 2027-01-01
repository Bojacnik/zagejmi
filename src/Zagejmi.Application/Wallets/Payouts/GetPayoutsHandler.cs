using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Domain.Profiles;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     A player's earnings and payouts.
/// </summary>
/// <param name="Balance">Everything in the wallet.</param>
/// <param name="Available">What can be paid out now; the rest was earned recently.</param>
/// <param name="Open">The payout waiting for an admin, or <see langword="null" />.</param>
/// <param name="Closed">The last finished payouts, newest first.</param>
public sealed record PayoutsView(long Balance, long Available, Payout? Open, IReadOnlyList<Payout> Closed);

/// <summary>
///     Reads a player's payouts. Allowed in ghost mode.
/// </summary>
public sealed class GetPayoutsHandler : IHandlerRequest<Guid, Result<PayoutsView>>
{
    private const int MaxShown = 20;

    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IWalletRepository walletRepository;
    private readonly IPayoutRepository payoutRepository;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="GetPayoutsHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="walletRepository">The wallet repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="clock">The clock.</param>
    public GetPayoutsHandler(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IWalletRepository walletRepository,
        IPayoutRepository payoutRepository,
        TimeProvider clock)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.walletRepository = walletRepository;
        this.payoutRepository = payoutRepository;
        this.clock = clock;
    }

    /// <summary>
    ///     Reads the payouts.
    /// </summary>
    /// <param name="request">The signed-in user's ID.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The payouts, or a failure when the user has no player profile.</returns>
    public async Task<Result<PayoutsView>> Handle(Guid request, CancellationToken cancellationToken = default)
    {
        Result<Guid> player = await WalletOwners.ResolveAsync(
            this.userRepository, this.profileRepository, request, ProfileType.Player, cancellationToken);
        if (player.IsFailure)
        {
            return Result<PayoutsView>.Failure(player.Error!);
        }

        IReadOnlyList<Account> accounts = await this.walletRepository.GetAccountsAsync(player.Value, cancellationToken);
        long balance = accounts.FirstOrDefault(a => a.Kind == AccountKind.PlayerEarnings)?.Balance ?? 0;
        IReadOnlyList<PlayerEarning> earned = await this.payoutRepository.GetEarningsAsync(player.Value, cancellationToken);
        IReadOnlyList<Payout> payouts = await this.payoutRepository.GetForPlayerAsync(player.Value, MaxShown, cancellationToken);
        return new PayoutsView(
            balance,
            Payout.Available(balance, earned, this.clock.GetUtcNow()),
            payouts.FirstOrDefault(p => p.IsOpen),
            [.. payouts.Where(p => !p.IsOpen)]);
    }
}
