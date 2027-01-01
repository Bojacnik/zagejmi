using System;

namespace Zagejmi.Domain.Auth;

/// <summary>
///     A permanent ban of an account, stored instead of the user.
/// </summary>
/// <param name="UserId">The banned user.</param>
/// <param name="BannedBy">The admin who decided.</param>
/// <param name="Reason">Why.</param>
/// <param name="BannedAt">When.</param>
/// <param name="BlocksEmail">Whether the mailbox of the account is known and cannot register again.</param>
public sealed record AccountBan(Guid UserId, Guid BannedBy, string Reason, DateTimeOffset BannedAt, bool BlocksEmail)
{
    /// <summary>
    ///     The longest reason.
    /// </summary>
    public const int ReasonMaxLength = 500;
}
