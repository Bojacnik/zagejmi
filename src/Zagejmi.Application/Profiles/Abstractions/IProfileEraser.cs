using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Zagejmi.Application.Profiles.Abstractions;

/// <summary>
///     Removes personal data from the profiles of a deleted account. The rows stay, because reviews and orders refer to them.
/// </summary>
public interface IProfileEraser
{
    /// <summary>
    ///     Empties the user's profiles and deletes their services, subscriptions and received reviews, all or nothing.
    /// </summary>
    /// <param name="userId">The user who owned the profiles.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The pictures that no profile or service uses any more.</returns>
    Task<IReadOnlyList<Guid>> EraseAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Deletes every recommendation and service review the user wrote, also when the profile was erased before.
    /// </summary>
    /// <param name="userId">The user who owned the profiles.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The task representing the asynchronous operation.</returns>
    Task DeleteWrittenReviewsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Counts what <see cref="DeleteWrittenReviewsAsync" /> would delete.
    /// </summary>
    /// <param name="userId">The user who owned the profiles.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The number of recommendations and service reviews.</returns>
    Task<int> CountWrittenReviewsAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Keeps only the pictures that no profile or service uses. Identical pictures are stored once, so a picture uploaded
    ///     by one user may be shown by another.
    /// </summary>
    /// <param name="pictureIds">The pictures to check.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The unused ones.</returns>
    Task<IReadOnlyList<Guid>> GetUnusedPicturesAsync(
        IReadOnlyCollection<Guid> pictureIds,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Finds owners whose user is gone while a profile still holds their data.
    /// </summary>
    /// <param name="createdBefore">Skips newer profiles; their registration may still be running.</param>
    /// <param name="take">The highest number of owners to return.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The IDs of the missing users.</returns>
    Task<IReadOnlyList<Guid>> GetAbandonedUserIdsAsync(
        DateTimeOffset createdBefore,
        int take,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the erased profiles, whose messages go away as soon as their orders are closed.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The profile IDs.</returns>
    Task<IReadOnlyList<Guid>> GetErasedProfileIdsAsync(CancellationToken cancellationToken = default);
}
