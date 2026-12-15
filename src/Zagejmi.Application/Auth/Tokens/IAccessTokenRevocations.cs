using System;
using System.Threading;
using System.Threading.Tasks;

namespace Zagejmi.Application.Auth.Tokens;

/// <summary>
///     The list of access tokens (by JWT ID) that must no longer be accepted although they have not expired yet,
///     e.g. because their user signed out.
/// </summary>
public interface IAccessTokenRevocations
{
    /// <summary>
    ///     Revokes an access token until it would have expired anyway. Revoking a token twice is harmless.
    /// </summary>
    /// <param name="userId">The user the token was issued to.</param>
    /// <param name="jwtId">The token's <c>jti</c> claim.</param>
    /// <param name="expiresAt">The token's expiry; the entry is not needed after it.</param>
    /// <param name="reason">Why the token was revoked (for auditing).</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes once the token is revoked.</returns>
    Task RevokeAsync(
        Guid userId,
        string jwtId,
        DateTimeOffset expiresAt,
        string reason,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Tells whether an access token has been revoked.
    /// </summary>
    /// <param name="jwtId">The token's <c>jti</c> claim.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true" /> when the token must be rejected.</returns>
    Task<bool> IsRevokedAsync(string jwtId, CancellationToken cancellationToken = default);
}
