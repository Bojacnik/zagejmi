using System;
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
///     A player takes a payout request back.
/// </summary>
/// <param name="UserId">The signed-in user.</param>
/// <param name="PayoutId">The payout.</param>
public sealed record CancelPayoutCommand(Guid UserId, Guid PayoutId);

/// <summary>
///     Cancels a payout an admin has not started yet and returns its Goins.
/// </summary>
public sealed class CancelPayoutHandler : IHandlerRequest<CancelPayoutCommand, Result>
{
    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IWalletRepository walletRepository;
    private readonly IPayoutRepository payoutRepository;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="CancelPayoutHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="walletRepository">The wallet repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="clock">The clock.</param>
    public CancelPayoutHandler(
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

    /// <inheritdoc />
    public async Task<Result> Handle(CancelPayoutCommand request, CancellationToken cancellationToken = default)
    {
        Result<Guid> player = await WalletOwners.ResolveAsync(
            this.userRepository, this.profileRepository, request.UserId, ProfileType.Player, cancellationToken);
        if (player.IsFailure)
        {
            return Result.Failure(player.Error!);
        }

        Payout? payout = await this.payoutRepository.GetAsync(request.PayoutId, cancellationToken);
        if (payout is null || payout.PlayerProfileId != player.Value)
        {
            return Result.Failure(PayoutErrors.NotFound(request.PayoutId));
        }

        if (payout.Status != PayoutStatus.Requested)
        {
            return Result.Failure(PayoutErrors.Changed);
        }

        Account earnings = await this.walletRepository.GetOrOpenAccountAsync(player.Value, AccountKind.PlayerEarnings, cancellationToken);
        (Payout cancelled, LedgerTransaction money) = payout.Cancel(earnings, this.clock.GetUtcNow());
        return await this.payoutRepository.SaveAsync(cancelled, money, cancellationToken) == PayoutWriteOutcome.Saved
            ? Result.Success()
            : Result.Failure(PayoutErrors.Changed);
    }
}
