using System;

namespace Zagejmi.Infrastructure.Auth.Users.Records;

/// <summary>
///     A permanent ban. Deliberately not tied to the user row, which the ban removes.
/// </summary>
public record AccountBanRecord
{
    /// <summary>
    ///     Gets the banned user; the key.
    /// </summary>
    public required Guid UserId { get; init; }

    /// <summary>
    ///     Gets the fingerprint of the canonical email, or <see langword="null" /> when the mailbox is not known.
    /// </summary>
    public string? EmailFingerprint { get; init; }

    /// <summary>
    ///     Gets the reason.
    /// </summary>
    public required string Reason { get; init; }

    /// <summary>
    ///     Gets the admin who decided.
    /// </summary>
    public required Guid BannedBy { get; init; }

    /// <summary>
    ///     Gets when the account was banned.
    /// </summary>
    public required DateTimeOffset BannedAt { get; init; }

    /// <summary>
    ///     Gets when everything of the account was removed, or <see langword="null" /> while something is left.
    /// </summary>
    public DateTimeOffset? FinishedAt { get; init; }
}
