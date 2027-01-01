using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.Users.BanUser;

/// <summary>
///     Who may ban whom. The admin page and the ban itself ask the same questions.
/// </summary>
public sealed class BanRules
{
    /// <summary>
    ///     The error for somebody who is not an admin.
    /// </summary>
    public static readonly ErrorDetail AdminRequired = new(
        "Admin.Required",
        "Tohle může jen administrátor.",
        ErrorType.Forbidden);

    /// <summary>
    ///     The error for an account banned before.
    /// </summary>
    public static readonly ErrorDetail AlreadyBanned = ErrorDetail.Conflict("Ban.AlreadyBanned", "Tenhle účet už je zakázaný.");

    /// <summary>
    ///     The error while an admin is sending money to the account.
    /// </summary>
    public static readonly ErrorDetail PayoutInProgress = ErrorDetail.Conflict(
        "Ban.PayoutInProgress",
        "Výplata tohoto účtu se právě posílá. Nejdřív ji dokonči nebo zamítni.");

    private static readonly ErrorDetail Self = ErrorDetail.Conflict("Ban.Self", "Vlastní účet zakázat nejde.");

    private static readonly ErrorDetail Admin = ErrorDetail.Conflict("Ban.Admin", "Účet administrátora zakázat nejde.");

    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IPayoutRepository payoutRepository;
    private readonly IAccountBanRepository banRepository;
    private readonly AdminOptions admins;

    /// <summary>
    ///     Initializes a new instance of the <see cref="BanRules" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="banRepository">The ban repository.</param>
    /// <param name="admins">Who the admins are.</param>
    public BanRules(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IPayoutRepository payoutRepository,
        IAccountBanRepository banRepository,
        IOptions<AdminOptions> admins)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.payoutRepository = payoutRepository;
        this.banRepository = banRepository;
        this.admins = admins.Value;
    }

    /// <summary>
    ///     Checks that the signed-in user is an admin.
    /// </summary>
    /// <param name="userId">The signed-in user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true" /> for an admin.</returns>
    public async Task<bool> IsAdminAsync(Guid userId, CancellationToken cancellationToken) =>
        await this.userRepository.GetByIdAsync(userId, cancellationToken) is { } user && this.admins.IsAdmin(user);

    /// <summary>
    ///     Finds out why an account cannot be banned.
    /// </summary>
    /// <param name="adminId">The admin.</param>
    /// <param name="userId">The user to ban.</param>
    /// <param name="user">The user, or <see langword="null" /> when the account was deleted.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The reason, or <see langword="null" /> when the ban is possible.</returns>
    public async Task<ErrorDetail?> RefusalAsync(Guid adminId, Guid userId, User? user, CancellationToken cancellationToken)
    {
        if (await this.banRepository.GetAsync(userId, cancellationToken) is not null)
        {
            return AlreadyBanned;
        }

        PlayerProfile? player = await this.profileRepository.GetPlayerByUserIdAsync(userId, cancellationToken);
        if (user is null && player is null
            && await this.profileRepository.GetCustomerByUserIdAsync(userId, cancellationToken) is null)
        {
            return new ErrorDetail("Ban.NotFound", "Tenhle účet neexistuje.", ErrorType.NotFound);
        }

        if (adminId == userId)
        {
            return Self;
        }

        if (user is not null && this.admins.IsAdmin(user))
        {
            return Admin;
        }

        if (player is null)
        {
            return null;
        }

        // A new payout needs the previous one closed, so an open one is always the newest.
        IReadOnlyList<Payout> newest = await this.payoutRepository.GetForPlayerAsync(player.Id, 1, cancellationToken);
        return newest.Any(p => p.Status == PayoutStatus.Sending) ? PayoutInProgress : null;
    }
}
