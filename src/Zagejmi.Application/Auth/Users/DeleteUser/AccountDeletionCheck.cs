using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Application.Wallets.TopUps;
using Zagejmi.Domain.Orders;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Auth.Users.DeleteUser;

/// <summary>
///     Counts what a user loses by deleting their account. The settings page shows it and the deletion checks it again.
/// </summary>
public sealed class AccountDeletionCheck
{
    private readonly IProfileRepository profileRepository;
    private readonly IOrderRepository orderRepository;
    private readonly IWalletRepository walletRepository;
    private readonly ITopUpRepository topUpRepository;
    private readonly IPayoutRepository payoutRepository;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AccountDeletionCheck" /> class.
    /// </summary>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="orderRepository">The order repository.</param>
    /// <param name="walletRepository">The wallet repository.</param>
    /// <param name="topUpRepository">The top-up repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    public AccountDeletionCheck(
        IProfileRepository profileRepository,
        IOrderRepository orderRepository,
        IWalletRepository walletRepository,
        ITopUpRepository topUpRepository,
        IPayoutRepository payoutRepository)
    {
        this.profileRepository = profileRepository;
        this.orderRepository = orderRepository;
        this.walletRepository = walletRepository;
        this.topUpRepository = topUpRepository;
        this.payoutRepository = payoutRepository;
    }

    /// <summary>
    ///     Counts the orders and Goins of a user.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>What the user loses.</returns>
    public async Task<AccountDeletionSummary> GetAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        CustomerProfile? customer = await this.profileRepository.GetCustomerByUserIdAsync(userId, cancellationToken);
        PlayerProfile? player = await this.profileRepository.GetPlayerByUserIdAsync(userId, cancellationToken);
        List<Guid> profileIds = [];
        long paid = 0;
        long bonus = 0;
        long earnings = 0;
        long pending = 0;
        bool openPayout = false;

        if (customer is not null)
        {
            profileIds.Add(customer.Id);
            IReadOnlyList<Account> accounts = await this.walletRepository.GetAccountsAsync(customer.Id, cancellationToken);
            paid = Balance(accounts, AccountKind.CustomerPaid);
            bonus = Balance(accounts, AccountKind.CustomerBonus);
            pending = await this.topUpRepository.GetOpenTotalAsync(customer.Id, cancellationToken);
        }

        if (player is not null)
        {
            profileIds.Add(player.Id);
            earnings = Balance(
                await this.walletRepository.GetAccountsAsync(player.Id, cancellationToken),
                AccountKind.PlayerEarnings);

            // A new payout needs the previous one closed, so an open one is always the newest.
            openPayout = (await this.payoutRepository.GetForPlayerAsync(player.Id, 1, cancellationToken)).Any(p => p.IsOpen);
        }

        IReadOnlyList<Order> open = await this.orderRepository.GetOpenAsync(profileIds, cancellationToken);
        foreach (Order order in open.Where(o => o.CustomerProfileId == customer?.Id))
        {
            // Deleting the account refunds these first, so the Goins are lost from the wallet.
            EscrowFunding refund = await this.orderRepository.GetEscrowFundingAsync(order.Id, cancellationToken);
            paid += refund.Paid;
            bonus += refund.BonusTotal;
        }

        foreach (Order order in await this.orderRepository.GetUnsettledAsync(profileIds, cancellationToken))
        {
            if (order.PlayerProfileId == player?.Id)
            {
                pending += order.PlayerShare;
            }
            else if (order.Status == OrderStatus.Disputed)
            {
                pending += (await this.orderRepository.GetEscrowFundingAsync(order.Id, cancellationToken)).Paid;
            }
        }

        return new AccountDeletionSummary(open.Count, paid, bonus, earnings, pending, openPayout);
    }

    private static long Balance(IReadOnlyList<Account> accounts, AccountKind kind) =>
        accounts.FirstOrDefault(a => a.Kind == kind)?.Balance ?? 0;
}
