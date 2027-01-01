using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Passwords;
using Zagejmi.Application.Auth.RateLimiting;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     A player asks to get earnings on a bank account.
/// </summary>
/// <param name="UserId">The signed-in user.</param>
/// <param name="Goins">The number of Goins; 1 Goin = 1 CZK.</param>
/// <param name="Holder">The name of the account holder.</param>
/// <param name="AccountNumber">The Czech account number.</param>
/// <param name="Password">The user's password, entered again.</param>
/// <param name="IsAdult">Whether the player confirmed being at least 18.</param>
public sealed record RequestPayoutCommand(
    Guid UserId,
    long Goins,
    string Holder,
    string AccountNumber,
    string Password,
    bool IsAdult)
{
    /// <summary>
    ///     Keeps the password and the account out of logs.
    /// </summary>
    /// <returns>Only who asks for how much.</returns>
    public override string ToString() => $"{nameof(RequestPayoutCommand)} {{ UserId = {this.UserId}, Goins = {this.Goins} }}";
}

/// <summary>
///     Stores a payout request and takes its Goins from the wallet, so they cannot be used twice.
/// </summary>
public sealed class RequestPayoutHandler : IHandlerRequest<RequestPayoutCommand, Result>
{
    /// <summary>
    ///     The longest name of an account holder.
    /// </summary>
    public const int HolderMaxLength = 100;

    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IWalletRepository walletRepository;
    private readonly IPayoutRepository payoutRepository;
    private readonly IPayoutAccountProtector protector;
    private readonly PayoutAccess access;
    private readonly IPasswordHasher passwordHasher;
    private readonly AuthRateLimiter rateLimiter;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RequestPayoutHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="walletRepository">The wallet repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="protector">Encrypts the account.</param>
    /// <param name="access">Whether payouts are turned on.</param>
    /// <param name="passwordHasher">The password hasher.</param>
    /// <param name="rateLimiter">Limits password guesses, together with sign-in attempts.</param>
    /// <param name="clock">The clock.</param>
    public RequestPayoutHandler(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IWalletRepository walletRepository,
        IPayoutRepository payoutRepository,
        IPayoutAccountProtector protector,
        PayoutAccess access,
        IPasswordHasher passwordHasher,
        AuthRateLimiter rateLimiter,
        TimeProvider clock)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.walletRepository = walletRepository;
        this.payoutRepository = payoutRepository;
        this.protector = protector;
        this.access = access;
        this.passwordHasher = passwordHasher;
        this.rateLimiter = rateLimiter;
        this.clock = clock;
    }

    /// <inheritdoc />
    public async Task<Result> Handle(RequestPayoutCommand request, CancellationToken cancellationToken = default)
    {
        if (!this.access.IsAvailable)
        {
            return Result.Failure(PayoutErrors.Unavailable);
        }

        User? user = await this.userRepository.GetByIdAsync(request.UserId, cancellationToken);
        if (user is null)
        {
            return Result.Failure(ErrorDetail.NotFound(nameof(User), request.UserId));
        }

        if (user.IsGhostMode)
        {
            return Result.Failure(ProfileErrors.GhostMode);
        }

        if (await this.profileRepository.GetPlayerByUserIdAsync(user.Id, cancellationToken) is not { } player)
        {
            return Result.Failure(ProfileErrors.PlayerMissing(user.GrammaticalGender));
        }

        if (CheckForm(request, out BankAccountNumber? number) is { } invalid)
        {
            return Result.Failure(invalid);
        }

        DateTimeOffset now = this.clock.GetUtcNow();
        Account earnings = await this.walletRepository.GetOrOpenAccountAsync(player.Id, AccountKind.PlayerEarnings, cancellationToken);
        IReadOnlyList<PlayerEarning> earned = await this.payoutRepository.GetEarningsAsync(player.Id, cancellationToken);
        long available = Payout.Available(earnings.Balance, earned, now);
        if (request.Goins > available)
        {
            return Result.Failure(PayoutErrors.NotEnough(available));
        }

        // Last, so a typo elsewhere does not use up a password attempt.
        if (this.rateLimiter.TryLogin(user.AuthCredentials.UserName) is { } tooMany)
        {
            return Result.Failure(tooMany);
        }

        if (string.IsNullOrEmpty(request.Password)
            || !this.passwordHasher.Verify(user.AuthCredentials.PasswordHash, request.Password))
        {
            return Result.Failure(PayoutErrors.Password);
        }

        Payout payout = new()
        {
            Id = Guid.CreateVersion7(),
            PlayerProfileId = player.Id,
            Goins = request.Goins,
            FromBonus = Payout.BonusShare(
                earned,
                await this.payoutRepository.GetPaidTotalAsync(player.Id, cancellationToken),
                request.Goins),
            CreatedAt = now,
            ProtectedAccount = this.protector.Protect(new PayoutAccount(request.Holder.Trim(), number!.ToString())),
            AccountEnding = number.Ending,
        };
        PayoutWriteOutcome outcome = await this.payoutRepository.AddAsync(
            payout,
            LedgerTransaction.Payout(payout.Id, payout.Goins, earnings, now),
            cancellationToken);
        if (outcome == PayoutWriteOutcome.Saved
            && await this.userRepository.GetByIdAsync(user.Id, CancellationToken.None) is null)
        {
            await OrphanedPayouts.CancelAsync(player.Id, this.walletRepository, this.payoutRepository, now);
            return Result.Failure(ErrorDetail.NotFound(nameof(User), request.UserId));
        }

        return outcome switch
        {
            PayoutWriteOutcome.Saved => Result.Success(),
            PayoutWriteOutcome.AlreadyOpen => Result.Failure(PayoutErrors.AlreadyOpen),
            _ => Result.Failure(PayoutErrors.Changed),
        };
    }

    private static ErrorDetail? CheckForm(RequestPayoutCommand request, out BankAccountNumber? number)
    {
        number = null;
        if (request.Goins < Payout.MinGoins)
        {
            return PayoutErrors.TooSmall;
        }

        if (string.IsNullOrWhiteSpace(request.Holder) || request.Holder.Trim().Length > HolderMaxLength)
        {
            return PayoutErrors.Holder;
        }

        if (!BankAccountNumber.TryParse(request.AccountNumber, out number))
        {
            return PayoutErrors.Account;
        }

        return request.IsAdult ? null : PayoutErrors.NotAdult;
    }
}
