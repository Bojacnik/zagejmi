using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Orders;

namespace Zagejmi.Application.Orders;

/// <summary>
///     Cancels and refunds the orders of an account that goes away, on either side, when the service has not been provided
///     yet.
/// </summary>
public sealed class OpenOrderCanceller
{
    private readonly IProfileRepository profileRepository;
    private readonly IOrderRepository orderRepository;
    private readonly OrderMoney orderMoney;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="OpenOrderCanceller" /> class.
    /// </summary>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="orderRepository">The order repository.</param>
    /// <param name="orderMoney">Stores the cancellations with their refunds.</param>
    /// <param name="clock">The clock.</param>
    public OpenOrderCanceller(
        IProfileRepository profileRepository,
        IOrderRepository orderRepository,
        OrderMoney orderMoney,
        TimeProvider clock)
    {
        this.profileRepository = profileRepository;
        this.orderRepository = orderRepository;
        this.orderMoney = orderMoney;
        this.clock = clock;
    }

    /// <summary>
    ///     Cancels every open order of the user. Not cancellable: stopping halfway would leave a few orders cancelled and
    ///     nothing else done.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>
    ///     <see langword="false" /> when the other side changed an order at the same moment; trying again picks up where this
    ///     ended.
    /// </returns>
    public async Task<bool> CancelAsync(Guid userId)
    {
        List<Guid> profileIds = [];
        if (await this.profileRepository.GetCustomerByUserIdAsync(userId, CancellationToken.None) is { } customer)
        {
            profileIds.Add(customer.Id);
        }

        if (await this.profileRepository.GetPlayerByUserIdAsync(userId, CancellationToken.None) is { } player)
        {
            profileIds.Add(player.Id);
        }

        foreach (Order order in await this.orderRepository.GetOpenAsync(profileIds, CancellationToken.None))
        {
            DateTimeOffset now = this.clock.GetUtcNow();
            OrderStatus previous = order.Status;
            Order.MoneyMove move = order.CancelForDeletedAccount(now);
            if (await this.orderMoney.SaveAsync(order, previous, move, now, CancellationToken.None) != OrderWriteOutcome.Saved)
            {
                return false;
            }
        }

        return true;
    }
}
