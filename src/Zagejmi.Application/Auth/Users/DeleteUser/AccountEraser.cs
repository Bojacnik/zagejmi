using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Zagejmi.Application.Images.Abstractions;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Domain.Images;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Profiles.Players;

namespace Zagejmi.Application.Auth.Users.DeleteUser;

/// <summary>
///     Removes what a user leaves behind once their account is gone: a payout requested in the last moment, the profiles,
///     their pictures and the messages in closed orders. Repeating it is harmless.
/// </summary>
public sealed partial class AccountEraser
{
    private static readonly TimeSpan PictureTimeout = TimeSpan.FromSeconds(30);

    private readonly IProfileEraser profileEraser;
    private readonly IProfileRepository profileRepository;
    private readonly IOrderMessageRepository messageRepository;
    private readonly IWalletRepository walletRepository;
    private readonly IPayoutRepository payoutRepository;
    private readonly IImageStorage imageStorage;
    private readonly IImageBlobRepository imageBlobRepository;
    private readonly TimeProvider clock;
    private readonly ILogger<AccountEraser> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AccountEraser" /> class.
    /// </summary>
    /// <param name="profileEraser">Empties the profiles.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="messageRepository">The message repository.</param>
    /// <param name="walletRepository">The wallet repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="imageStorage">Stores image files.</param>
    /// <param name="imageBlobRepository">Stores image metadata.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="logger">The logger.</param>
    public AccountEraser(
        IProfileEraser profileEraser,
        IProfileRepository profileRepository,
        IOrderMessageRepository messageRepository,
        IWalletRepository walletRepository,
        IPayoutRepository payoutRepository,
        IImageStorage imageStorage,
        IImageBlobRepository imageBlobRepository,
        TimeProvider clock,
        ILogger<AccountEraser> logger)
    {
        this.profileEraser = profileEraser;
        this.profileRepository = profileRepository;
        this.messageRepository = messageRepository;
        this.walletRepository = walletRepository;
        this.payoutRepository = payoutRepository;
        this.imageStorage = imageStorage;
        this.imageBlobRepository = imageBlobRepository;
        this.clock = clock;
        this.logger = logger;
    }

    /// <summary>
    ///     Erases what a removed user left behind.
    /// </summary>
    /// <param name="userId">The removed user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the personal data is gone.</returns>
    public async Task EraseAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        DateTimeOffset now = this.clock.GetUtcNow();
        List<Guid> profileIds = [];
        if (await this.profileRepository.GetCustomerByUserIdAsync(userId, cancellationToken) is CustomerProfile customer)
        {
            profileIds.Add(customer.Id);
        }

        if (await this.profileRepository.GetPlayerByUserIdAsync(userId, cancellationToken) is PlayerProfile player)
        {
            profileIds.Add(player.Id);
            await OrphanedPayouts.CancelAsync(player.Id, this.walletRepository, this.payoutRepository, now);
        }

        // Messages go first: the erased profile marks the account as finished, so a failure before it is tried again.
        await this.messageRepository.RemoveFromClosedAsync(profileIds, cancellationToken);
        IReadOnlyList<Guid> left = await this.profileEraser.EraseAsync(userId, now, cancellationToken);
        await this.DeletePicturesAsync(left, cancellationToken);
        await this.DeleteUnusedPicturesAsync(profileIds, cancellationToken);
    }

    /// <summary>
    ///     Deletes everything uploaded for erased profiles that nobody else shows: pictures they replaced long ago and
    ///     pictures an earlier attempt could not delete.
    /// </summary>
    /// <param name="erasedProfileIds">The erased profiles.</param>
    /// <param name="cancellationToken">A token to stop before the next picture.</param>
    /// <returns>A task that completes when the pictures were tried.</returns>
    public async Task DeleteUnusedPicturesAsync(
        IReadOnlyCollection<Guid> erasedProfileIds,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Guid> uploaded = await this.imageBlobRepository.GetIdsByProfilesAsync(erasedProfileIds, cancellationToken);
        await this.DeletePicturesAsync(
            await this.profileEraser.GetUnusedPicturesAsync(uploaded, cancellationToken),
            cancellationToken);
    }

    private async Task DeletePicturesAsync(IReadOnlyList<Guid> pictureIds, CancellationToken cancellationToken)
    {
        foreach (Guid pictureId in pictureIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await this.DeletePictureAsync(pictureId);
            }
            catch (OperationCanceledException ex)
            {
                // The storage does not answer; the job tries all of them again.
                this.LogPictureLeft(ex, pictureId);
                return;
            }
            catch (Exception ex)
            {
                this.LogPictureLeft(ex, pictureId);
            }
        }
    }

    /// <summary>
    ///     Deletes one picture. Not cancellable by the caller: a row without its file would be handed to the next person who
    ///     uploads the same picture.
    /// </summary>
    private async Task DeletePictureAsync(Guid pictureId)
    {
        using CancellationTokenSource timeout = new(PictureTimeout);
        if (await this.imageBlobRepository.GetByIdAsync(pictureId, timeout.Token) is ImageBlob blob)
        {
            // The row is the only way to find the file, so it goes last.
            await this.imageStorage.DeleteAsync(blob.BlobKey, timeout.Token);
            await this.imageBlobRepository.DeleteAsync(pictureId, CancellationToken.None);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Picture {PictureId} of a deleted account could not be deleted.")]
    private partial void LogPictureLeft(Exception exception, Guid pictureId);
}
