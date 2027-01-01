using System;

namespace Zagejmi.Application.Auth.Users.BanUser;

/// <summary>
///     Bans an account for good.
/// </summary>
/// <param name="AdminId">The signed-in admin.</param>
/// <param name="UserId">The user to ban; the account may be deleted already.</param>
/// <param name="Reason">Why; the user gets it by email.</param>
public sealed record BanUserCommand(Guid AdminId, Guid UserId, string? Reason);

/// <summary>
///     What happened after the ban was stored.
/// </summary>
/// <param name="Completed">Whether everything was removed; otherwise the background job finishes it.</param>
/// <param name="EmailSent">Whether the user got the reason, or <see langword="null" /> for a deleted account.</param>
public sealed record BanOutcome(bool Completed, bool? EmailSent);
