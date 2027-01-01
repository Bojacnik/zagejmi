using System;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Auth.Users.DeleteUser;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.Users.BanUser;

/// <summary>
///     Asks what a ban of one account would do.
/// </summary>
/// <param name="AdminId">The signed-in admin.</param>
/// <param name="UserId">The user.</param>
public sealed record GetBanPreviewQuery(Guid AdminId, Guid UserId);

/// <summary>
///     What a ban would do.
/// </summary>
/// <param name="Account">The account.</param>
/// <param name="Losses">The open orders and the Goins on the account.</param>
/// <param name="WrittenReviews">The recommendations and service reviews the user wrote.</param>
/// <param name="CanBlockEmail">Whether the mailbox is known and verified, so it can be blocked.</param>
/// <param name="Ban">The ban, when the account is banned already.</param>
/// <param name="Refusal">Why this account cannot be banned now, or <see langword="null" />.</param>
public sealed record BanPreview(
    FoundAccount Account,
    AccountDeletionSummary Losses,
    int WrittenReviews,
    bool CanBlockEmail,
    AccountBan? Ban,
    ErrorDetail? Refusal);

/// <summary>
///     Shows an admin what a ban removes before they confirm it.
/// </summary>
public sealed class GetBanPreviewHandler : IHandlerRequest<GetBanPreviewQuery, Result<BanPreview>>
{
    private readonly IUserRepository userRepository;
    private readonly IAccountBanRepository banRepository;
    private readonly IProfileEraser profileEraser;
    private readonly AccountDeletionCheck deletionCheck;
    private readonly BanRules rules;

    /// <summary>
    ///     Initializes a new instance of the <see cref="GetBanPreviewHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="banRepository">The ban repository.</param>
    /// <param name="profileEraser">Counts the written reviews.</param>
    /// <param name="deletionCheck">Counts the orders and the Goins.</param>
    /// <param name="rules">Who may ban whom.</param>
    public GetBanPreviewHandler(
        IUserRepository userRepository,
        IAccountBanRepository banRepository,
        IProfileEraser profileEraser,
        AccountDeletionCheck deletionCheck,
        BanRules rules)
    {
        this.userRepository = userRepository;
        this.banRepository = banRepository;
        this.profileEraser = profileEraser;
        this.deletionCheck = deletionCheck;
        this.rules = rules;
    }

    /// <inheritdoc />
    public async Task<Result<BanPreview>> Handle(GetBanPreviewQuery request, CancellationToken cancellationToken = default)
    {
        if (!await this.rules.IsAdminAsync(request.AdminId, cancellationToken))
        {
            return Result<BanPreview>.Failure(BanRules.AdminRequired);
        }

        User? user = await this.userRepository.GetByIdAsync(request.UserId, cancellationToken);
        ErrorDetail? refusal = await this.rules.RefusalAsync(request.AdminId, request.UserId, user, cancellationToken);
        if (refusal is { Type: ErrorType.NotFound })
        {
            return Result<BanPreview>.Failure(refusal);
        }

        bool canBlockEmail = user is null
            ? await this.banRepository.CanBlockDeletedAsync(request.UserId, cancellationToken)
            : user.AuthCredentials.EmailVerifiedAt is not null;
        return new BanPreview(
            FoundAccount.From(request.UserId, user),
            await this.deletionCheck.GetAsync(request.UserId, cancellationToken),
            await this.profileEraser.CountWrittenReviewsAsync(request.UserId, cancellationToken),
            canBlockEmail,
            await this.banRepository.GetAsync(request.UserId, cancellationToken),
            refusal);
    }
}
