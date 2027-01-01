using System;

using Zagejmi.Application.Profiles;
using Zagejmi.Domain.Auth;

namespace Zagejmi.Application.Auth.Users.BanUser;

/// <summary>
///     An account as an admin sees it in the search.
/// </summary>
/// <param name="UserId">The user.</param>
/// <param name="Name">The user name, or a stand-in for a deleted account.</param>
/// <param name="Email">The email, or <see langword="null" /> for a deleted account.</param>
/// <param name="IsDeleted">Whether the account is gone.</param>
public sealed record FoundAccount(Guid UserId, string Name, string? Email, bool IsDeleted)
{
    /// <summary>
    ///     Describes an account.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="user">The user, or <see langword="null" /> when the account is gone.</param>
    /// <returns>The account.</returns>
    public static FoundAccount From(Guid userId, User? user) => user is null
        ? new FoundAccount(userId, $"{ProfileCard.DeletedName} {userId.ToString()[^8..]}", null, true)
        : new FoundAccount(userId, user.AuthCredentials.UserName, user.AuthCredentials.Email, false);
}
