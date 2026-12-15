using System;

namespace Zagejmi.Infrastructure.Auth.Users.Records;

/// <summary>
///     Records which user received the sign-up bonus of a mailbox. Deliberately not tied to the user row: deleting the
///     account must not free the bonus for a new registration.
/// </summary>
public record SignUpBonusClaimRecord
{
    /// <summary>
    ///     Gets the canonical email (see <c>CanonicalEmail</c> in the application layer); the key.
    /// </summary>
    public required string CanonicalEmail { get; init; }

    /// <summary>
    ///     Gets the user who claimed the bonus.
    /// </summary>
    public Guid UserId { get; init; }

    /// <summary>
    ///     Gets when the bonus was claimed.
    /// </summary>
    public DateTimeOffset ClaimedAt { get; init; }
}
