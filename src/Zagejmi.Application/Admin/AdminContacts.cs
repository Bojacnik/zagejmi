using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Domain.Auth;

namespace Zagejmi.Application.Admin;

/// <summary>
///     Finds where to write to the admins.
/// </summary>
internal static class AdminContacts
{
    /// <summary>
    ///     Gets the addresses of the configured admins who have a verified account.
    /// </summary>
    /// <param name="admins">Who the admins are.</param>
    /// <param name="users">The user repository.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The addresses.</returns>
    public static async Task<IReadOnlyList<string>> GetAsync(
        AdminOptions admins,
        IUserRepository users,
        CancellationToken cancellationToken)
    {
        List<string> addresses = [];
        foreach (string email in admins.Emails.Select(e => e.Trim()).Where(e => e.Length > 0))
        {
            if (await users.GetByUserNameOrEmailAsync(email, cancellationToken) is { } admin && admins.IsAdmin(admin))
            {
                addresses.Add(admin.AuthCredentials.Email);
            }
        }

        return addresses;
    }
}
