using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Domain.Auth;

namespace Zagejmi.Application.Auth.Users.Abstractions;

/// <summary>
///     Stores account bans. A banned mailbox is kept only as a fingerprint (see <see cref="IEmailFingerprint" />).
/// </summary>
public interface IAccountBanRepository
{
    /// <summary>
    ///     Stores a ban and removes the user, if the account still exists, in one transaction.
    /// </summary>
    /// <param name="ban">The ban; whether it blocks the mailbox is decided here.</param>
    /// <param name="canonicalEmail">
    ///     The mailbox as <see cref="CanonicalEmail.For" /> returns it, or <see langword="null" /> to take it from the
    ///     account's sign-up bonus.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The stored ban, or <see langword="null" /> when the account is banned already.</returns>
    Task<AccountBan?> TryBanAsync(AccountBan ban, string? canonicalEmail, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets the ban of an account.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The ban, or <see langword="null" />.</returns>
    Task<AccountBan?> GetAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Checks whether a mailbox belongs to a banned account.
    /// </summary>
    /// <param name="canonicalEmail">The mailbox as <see cref="CanonicalEmail.For" /> returns it.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true" /> when it must not register.</returns>
    Task<bool> IsEmailBannedAsync(string canonicalEmail, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Checks whether the mailbox of a deleted account is still known from its sign-up bonus.
    /// </summary>
    /// <param name="userId">The deleted user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true" /> when a ban would block the mailbox.</returns>
    Task<bool> CanBlockDeletedAsync(Guid userId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Gets banned users whose content has not been removed completely, oldest first.
    /// </summary>
    /// <param name="take">The highest number of users to return.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The user IDs.</returns>
    Task<IReadOnlyList<Guid>> GetUnfinishedAsync(int take, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Records that everything of a banned user was removed.
    /// </summary>
    /// <param name="userId">The banned user.</param>
    /// <param name="now">The current time.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The task representing the asynchronous operation.</returns>
    Task FinishAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken = default);
}
