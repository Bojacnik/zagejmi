using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Domain.Images;

namespace Zagejmi.Application.Images.Abstractions;

/// <summary>
///     Provides persistence operations for image blobs.
/// </summary>
public interface IImageBlobRepository
{
    /// <summary>
    ///     Looks up an existing blob by its unique blob key.
    /// </summary>
    /// <param name="blobKey">The unique blob key of the image blob to look up.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The image blob if found; otherwise, null.</returns>
    Task<ImageBlob?> GetByBlobKeyAsync(string blobKey, CancellationToken ct = default);

    /// <summary>
    ///     Finds everything uploaded for the given profiles, also pictures they replaced since; the storage folder of a
    ///     profile is <c>profiles/{profileId}</c>.
    /// </summary>
    /// <param name="profileIds">The profiles.</param>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The IDs of the pictures.</returns>
    Task<IReadOnlyList<Guid>> GetIdsByProfilesAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken ct = default);

    /// <summary>
    ///     Looks up an existing blob by its unique identifier.
    /// </summary>
    /// <param name="id">Identifier of the blob to look up.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Blob record if found, otherwise null.</returns>
    Task<ImageBlob?> GetByIdAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    ///     Looks up an existing blob by content hash, used to avoid storing duplicate images.
    /// </summary>
    /// <param name="sha256Hash">SHA-256 hash of the image content.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Blob record if found, otherwise null.</returns>
    Task<ImageBlob?> GetBySha256HashAsync(string sha256Hash, CancellationToken ct = default);

    /// <summary>
    ///     Adds a new image blob record to the repository.
    /// </summary>
    /// <param name="blob">The image blob to add.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The task representing the asynchronous operation.</returns>
    Task AddAsync(ImageBlob blob, CancellationToken ct = default);

    /// <summary>
    ///     Deletes an existing image blob record from the repository by its unique identifier.
    /// </summary>
    /// <param name="id">Identifier of the blob to delete.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The task representing the asynchronous operation.</returns>
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
