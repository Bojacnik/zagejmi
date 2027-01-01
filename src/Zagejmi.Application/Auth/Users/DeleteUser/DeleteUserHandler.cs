using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Passwords;
using Zagejmi.Application.Auth.RateLimiting;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Orders;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.Users.DeleteUser;

/// <summary>
///     Deletes a user account after checking the password again. Orders whose service has not been provided yet are
///     cancelled and refunded first. Finished orders keep running without the account: the customer confirms or the
///     deadline passes, and an admin decides reported ones. An open payout blocks the deletion, and a player with earnings,
///     or with finished orders that may still pay, has to confirm losing them.
/// </summary>
public sealed class DeleteUserHandler : IHandlerRequest<DeleteUserCommand, Result>
{
    private static readonly ErrorDetail InvalidPassword = ErrorDetail.Validation(
        "User.InvalidPassword",
        "Nesprávné heslo. Účet zůstal beze změny.");

    private static readonly ErrorDetail OrdersChanged = new(
        "User.OrdersChanged",
        "Některá z tvých objednávek se právě změnila. Zkus účet smazat znovu.",
        ErrorType.Conflict);

    private static readonly ErrorDetail OpenPayout = new(
        "User.OpenPayout",
        "Čeká ti výplata na účet. Zruš ji, nebo počkej, až bude vyřízená, a pak účet smaž.",
        ErrorType.Conflict);

    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IOrderRepository orderRepository;
    private readonly IOrderMessageRepository messageRepository;
    private readonly OrderMoney orderMoney;
    private readonly IWalletRepository walletRepository;
    private readonly IPayoutRepository payoutRepository;
    private readonly IPasswordHasher passwordHasher;
    private readonly AuthRateLimiter rateLimiter;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DeleteUserHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="orderRepository">The order repository.</param>
    /// <param name="messageRepository">The message repository.</param>
    /// <param name="orderMoney">Stores the cancellations with their refunds.</param>
    /// <param name="walletRepository">The wallet repository.</param>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="passwordHasher">The password hasher.</param>
    /// <param name="rateLimiter">Limits password guesses, together with sign-in attempts.</param>
    /// <param name="clock">The clock.</param>
    public DeleteUserHandler(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IOrderRepository orderRepository,
        IOrderMessageRepository messageRepository,
        OrderMoney orderMoney,
        IWalletRepository walletRepository,
        IPayoutRepository payoutRepository,
        IPasswordHasher passwordHasher,
        AuthRateLimiter rateLimiter,
        TimeProvider clock)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.orderRepository = orderRepository;
        this.messageRepository = messageRepository;
        this.orderMoney = orderMoney;
        this.walletRepository = walletRepository;
        this.payoutRepository = payoutRepository;
        this.passwordHasher = passwordHasher;
        this.rateLimiter = rateLimiter;
        this.clock = clock;
    }

    /// <inheritdoc />
    public async Task<Result> Handle(DeleteUserCommand request, CancellationToken cancellationToken = default)
    {
        User? user = await this.userRepository.GetByIdAsync(request.Id, cancellationToken);
        if (user is null)
        {
            return Result.Failure(ErrorDetail.NotFound(nameof(User), request.Id));
        }

        if (this.rateLimiter.TryLogin(user.AuthCredentials.UserName) is { } tooMany)
        {
            return Result.Failure(tooMany);
        }

        if (string.IsNullOrEmpty(request.Password)
            || !this.passwordHasher.Verify(user.AuthCredentials.PasswordHash, request.Password))
        {
            return Result.Failure(InvalidPassword);
        }

        if (await this.CheckEarningsAsync(user.Id, request.ForfeitEarnings, cancellationToken) is { } unpaid)
        {
            return Result.Failure(unpaid);
        }

        Result refunded = await this.CancelOpenOrdersAsync(user.Id, cancellationToken);
        if (refunded.IsFailure)
        {
            return refunded;
        }

        PlayerProfile? player = await this.profileRepository.GetPlayerByUserIdAsync(user.Id, cancellationToken);
        await this.userRepository.RemoveAsync(user.Id, cancellationToken);
        if (player is not null)
        {
            await OrphanedPayouts.CancelAsync(player.Id, this.walletRepository, this.payoutRepository, this.clock.GetUtcNow());
        }

        return Result.Success();
    }

    private async Task<ErrorDetail?> CheckEarningsAsync(Guid userId, bool forfeit, CancellationToken cancellationToken)
    {
        if (await this.profileRepository.GetPlayerByUserIdAsync(userId, cancellationToken) is not PlayerProfile player)
        {
            return null;
        }

        // A new payout needs the previous one closed, so an open one is always the newest.
        IReadOnlyList<Payout> newest = await this.payoutRepository.GetForPlayerAsync(player.Id, 1, cancellationToken);
        if (newest.Any(p => p.IsOpen))
        {
            return OpenPayout;
        }

        IReadOnlyList<Account> accounts = await this.walletRepository.GetAccountsAsync(player.Id, cancellationToken);
        long earnings = accounts.FirstOrDefault(a => a.Kind == AccountKind.PlayerEarnings)?.Balance ?? 0;
        long unconfirmed = (await this.orderRepository.GetUnpaidAsync(player.Id, cancellationToken)).Sum(o => o.PlayerShare);
        if (forfeit || (earnings == 0 && unconfirmed == 0))
        {
            return null;
        }

        string lost = unconfirmed == 0
            ? $"V peněžence máš výdělek {CzechText.Goins(earnings)}."
            : earnings == 0
                ? $"Za služby, které čekají na potvrzení, můžeš ještě dostat {CzechText.Goins(unconfirmed)}."
                : $"V peněžence máš výdělek {CzechText.Goins(earnings)} a za služby, které čekají na potvrzení, můžeš ještě dostat {CzechText.Goins(unconfirmed)}.";
        return new ErrorDetail(
            "User.UnpaidEarnings",
            $"{lost} Smazáním účtu o to přijdeš, potvrď to prosím.",
            ErrorType.Conflict);
    }

    private async Task<Result> CancelOpenOrdersAsync(Guid userId, CancellationToken cancellationToken)
    {
        List<Guid> profileIds = [];
        if (await this.profileRepository.GetCustomerByUserIdAsync(userId, cancellationToken) is { } customer)
        {
            profileIds.Add(customer.Id);
        }

        if (await this.profileRepository.GetPlayerByUserIdAsync(userId, cancellationToken) is { } player)
        {
            profileIds.Add(player.Id);
        }

        foreach (Order order in await this.orderRepository.GetOpenAsync(profileIds, cancellationToken))
        {
            DateTimeOffset now = this.clock.GetUtcNow();
            OrderStatus previous = order.Status;
            Order.MoneyMove move = order.CancelForDeletedAccount(now);
            OrderWriteOutcome outcome = await this.orderMoney.SaveAsync(order, previous, move, now, cancellationToken);
            if (outcome != OrderWriteOutcome.Saved)
            {
                // The other side acted at the same moment. The account stays; trying again picks up where this ended.
                return Result.Failure(OrdersChanged);
            }
        }

        await this.messageRepository.RemoveFromClosedAsync(profileIds, cancellationToken);

        return Result.Success();
    }
}
