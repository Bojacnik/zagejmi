using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     What an admin does with a payout.
/// </summary>
public enum PayoutDecision
{
    /// <summary>
    ///     Starts sending the money; the player cannot cancel any more.
    /// </summary>
    StartSending,

    /// <summary>
    ///     Continues instead of the admin who started; only then the account is shown.
    /// </summary>
    TakeOver,

    /// <summary>
    ///     Confirms that the money was sent.
    /// </summary>
    MarkPaid,

    /// <summary>
    ///     Refuses the payout and returns the Goins.
    /// </summary>
    Reject,
}

/// <summary>
///     An admin handles a payout.
/// </summary>
/// <param name="AdminUserId">The signed-in admin.</param>
/// <param name="PayoutId">The payout.</param>
/// <param name="Decision">What to do.</param>
/// <param name="Reason">Why it is refused; the player reads it.</param>
public sealed record DecidePayoutCommand(Guid AdminUserId, Guid PayoutId, PayoutDecision Decision, string? Reason = null);

/// <summary>
///     Moves a payout on: started, taken over, sent or refused.
/// </summary>
public sealed class DecidePayoutHandler : IHandlerRequest<DecidePayoutCommand, Result>
{
    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IWalletRepository walletRepository;
    private readonly IPayoutRepository payoutRepository;
    private readonly TimeProvider clock;
    private readonly AdminOptions admins;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DecidePayoutHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="walletRepository">The wallet repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="admins">Who the admins are.</param>
    public DecidePayoutHandler(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IWalletRepository walletRepository,
        IPayoutRepository payoutRepository,
        TimeProvider clock,
        IOptions<AdminOptions> admins)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.walletRepository = walletRepository;
        this.payoutRepository = payoutRepository;
        this.clock = clock;
        this.admins = admins.Value;
    }

    /// <inheritdoc />
    public async Task<Result> Handle(DecidePayoutCommand request, CancellationToken cancellationToken = default)
    {
        User? admin = await this.userRepository.GetByIdAsync(request.AdminUserId, cancellationToken);
        if (admin is null || !this.admins.IsAdmin(admin))
        {
            return Result.Failure(PayoutErrors.AdminRequired);
        }

        Payout? payout = await this.payoutRepository.GetAsync(request.PayoutId, cancellationToken);
        if (payout is null)
        {
            return Result.Failure(PayoutErrors.NotFound(request.PayoutId));
        }

        PlayerProfile? own = await this.profileRepository.GetPlayerByUserIdAsync(admin.Id, cancellationToken);
        if (payout.PlayerProfileId == own?.Id)
        {
            return Result.Failure(PayoutErrors.Own);
        }

        bool possible = request.Decision switch
        {
            PayoutDecision.StartSending => payout.Status == PayoutStatus.Requested,
            PayoutDecision.TakeOver or PayoutDecision.MarkPaid => payout.Status == PayoutStatus.Sending,
            _ => payout.IsOpen,
        };
        if (!possible)
        {
            return Result.Failure(PayoutErrors.Changed);
        }

        // The other admin may have sent the money already, so nobody else closes the payout without taking it over first.
        if (payout.Status == PayoutStatus.Sending
            && payout.HandledByUserId != admin.Id
            && request.Decision != PayoutDecision.TakeOver)
        {
            return Result.Failure(PayoutErrors.OtherAdmin);
        }

        DateTimeOffset now = this.clock.GetUtcNow();
        LedgerTransaction? money = null;
        switch (request.Decision)
        {
            case PayoutDecision.StartSending:
                payout = payout.StartSending(admin.Id);
                break;
            case PayoutDecision.TakeOver:
                payout = payout.TakeOver(admin.Id);
                break;
            case PayoutDecision.MarkPaid:
                payout = payout.MarkPaid(admin.Id, now);
                break;
            default:
                if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > Payout.RejectReasonMaxLength)
                {
                    return Result.Failure(PayoutErrors.Reason);
                }

                Account earnings = await this.walletRepository.GetOrOpenAccountAsync(
                    payout.PlayerProfileId, AccountKind.PlayerEarnings, cancellationToken);
                (payout, money) = payout.Reject(admin.Id, request.Reason, earnings, now);
                break;
        }

        return await this.payoutRepository.SaveAsync(payout, money, cancellationToken) == PayoutWriteOutcome.Saved
            ? Result.Success()
            : Result.Failure(PayoutErrors.Changed);
    }
}
