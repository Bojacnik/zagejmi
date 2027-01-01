using System;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Domain.Auth;

namespace Zagejmi.Application.Auth.Users.Abstractions;

/// <summary>
///     Represents a repository for managing user entities.
/// </summary>
public interface IUserRepository : IBasicRepository<User, Guid>
{
    /// <summary>
    ///     Checks whether the user still has an account. Called for every request with an access token.
    /// </summary>
    /// <param name="id">The user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="false" /> once the account is deleted.</returns>
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Checks whether the user name or the email is already used by anyone, as a user name or as an email
    ///     (case-insensitive). The cross check keeps a user name from shadowing someone's email at login.
    /// </summary>
    /// <param name="userName">The user name to check.</param>
    /// <param name="email">The email to check.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true" /> when either value is taken.</returns>
    Task<bool> IsUserNameOrEmailTakenAsync(
        string userName,
        string email,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Finds a user by user name or email (case-insensitive). An identifier containing <c>@</c> matches emails only,
    ///     any other matches user names only, so the result never depends on which of two rows comes first.
    /// </summary>
    /// <param name="userNameOrEmail">The user name or email.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The user, or <see langword="null" /> when none matches.</returns>
    Task<User?> GetByUserNameOrEmailAsync(string userNameOrEmail, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Reserves the sign-up bonus of a mailbox for the user. The first user to claim a canonical email keeps it for
    ///     good (also after their account is deleted); claiming again with the same user is harmless. Only a fingerprint of
    ///     the mailbox is stored.
    /// </summary>
    /// <param name="userId">The user who verified the email.</param>
    /// <param name="canonicalEmail">The email as <see cref="CanonicalEmail.For" /> returns it.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true" /> when the bonus of this mailbox belongs to the user.</returns>
    Task<bool> TryClaimSignUpBonusAsync(
        Guid userId,
        string canonicalEmail,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Replaces readable addresses among the bonus claims, stored by older versions, with their fingerprints.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>How many claims were replaced.</returns>
    Task<int> HidePlainBonusClaimsAsync(CancellationToken cancellationToken = default);
}
