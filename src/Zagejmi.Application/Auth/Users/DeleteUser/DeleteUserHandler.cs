using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Passwords;
using Zagejmi.Application.Auth.RateLimiting;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Orders;
using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.Users.DeleteUser;

/// <summary>
///     Deletes a user account after checking the password again. Orders whose service has not been provided yet are
///     cancelled and refunded first. Finished orders keep running without the account: the customer confirms or the
///     deadline passes, and an admin decides reported ones, so deleting an account never takes a player's earned pay.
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

    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IOrderRepository orderRepository;
    private readonly IOrderMessageRepository messageRepository;
    private readonly OrderMoney orderMoney;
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
    /// <param name="passwordHasher">The password hasher.</param>
    /// <param name="rateLimiter">Limits password guesses, together with sign-in attempts.</param>
    /// <param name="clock">The clock.</param>
    public DeleteUserHandler(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IOrderRepository orderRepository,
        IOrderMessageRepository messageRepository,
        OrderMoney orderMoney,
        IPasswordHasher passwordHasher,
        AuthRateLimiter rateLimiter,
        TimeProvider clock)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.orderRepository = orderRepository;
        this.messageRepository = messageRepository;
        this.orderMoney = orderMoney;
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

        Result refunded = await this.CancelOpenOrdersAsync(user.Id, cancellationToken);
        if (refunded.IsFailure)
        {
            return refunded;
        }

        await this.userRepository.RemoveAsync(user.Id, cancellationToken);
        return Result.Success();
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
