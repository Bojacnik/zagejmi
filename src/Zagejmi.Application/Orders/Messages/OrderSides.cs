using System;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Profiles.Abstractions;

namespace Zagejmi.Application.Orders.Messages;

/// <summary>
///     Finds the profile a user has on a side of an order.
/// </summary>
internal static class OrderSides
{
    /// <summary>
    ///     Gets the user's profile for a side.
    /// </summary>
    /// <param name="profiles">The profile repository.</param>
    /// <param name="userId">The user.</param>
    /// <param name="role">The side.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The profile, or <see langword="null" />.</returns>
    public static async Task<Guid?> GetSideProfileIdAsync(
        this IProfileRepository profiles,
        Guid userId,
        OrderRole role,
        CancellationToken cancellationToken)
    {
        return role == OrderRole.Customer
            ? (await profiles.GetCustomerByUserIdAsync(userId, cancellationToken))?.Id
            : (await profiles.GetPlayerByUserIdAsync(userId, cancellationToken))?.Id;
    }
}
