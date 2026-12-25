using System;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Orders;
using Zagejmi.Shared;

namespace Zagejmi.Application.Orders.Messages;

/// <summary>
///     Writes a message to the other side of an order.
/// </summary>
/// <param name="UserId">The signed-in user.</param>
/// <param name="OrderId">The order.</param>
/// <param name="From">The side the user writes as.</param>
/// <param name="Text">The text.</param>
public sealed record SendOrderMessageCommand(Guid UserId, Guid OrderId, OrderRole From, string? Text);

/// <summary>
///     Stores a message of a side of an open order. Not allowed in ghost mode.
/// </summary>
public sealed class SendOrderMessageHandler : IHandlerRequest<SendOrderMessageCommand, Result>
{
    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IOrderRepository orderRepository;
    private readonly IOrderMessageRepository messageRepository;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SendOrderMessageHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="orderRepository">The order repository.</param>
    /// <param name="messageRepository">The message repository.</param>
    /// <param name="clock">The clock.</param>
    public SendOrderMessageHandler(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IOrderRepository orderRepository,
        IOrderMessageRepository messageRepository,
        TimeProvider clock)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.orderRepository = orderRepository;
        this.messageRepository = messageRepository;
        this.clock = clock;
    }

    /// <inheritdoc />
    public async Task<Result> Handle(SendOrderMessageCommand request, CancellationToken cancellationToken = default)
    {
        string text = OrderMessage.Clean(request.Text);
        if (text.Length == 0)
        {
            return Result.Failure(OrderErrors.MessageEmpty);
        }

        if (text.Length > OrderMessage.MaxLength)
        {
            return Result.Failure(OrderErrors.MessageTooLong);
        }

        User? user = await this.userRepository.GetByIdAsync(request.UserId, cancellationToken);
        if (user is null)
        {
            return Result.Failure(ErrorDetail.NotFound(nameof(User), request.UserId));
        }

        if (user.IsGhostMode)
        {
            return Result.Failure(OrderErrors.GhostMode);
        }

        Order? order = await this.orderRepository.GetAsync(request.OrderId, cancellationToken);
        if (order is null)
        {
            return Result.Failure(OrderErrors.NotFound(request.OrderId));
        }

        Guid? myProfileId = await this.profileRepository.GetSideProfileIdAsync(user.Id, request.From, cancellationToken);
        if (myProfileId != (request.From == OrderRole.Customer ? order.CustomerProfileId : order.PlayerProfileId))
        {
            return Result.Failure(OrderErrors.NotYours);
        }

        OrderMessage message = new(Guid.CreateVersion7(), order.Id, request.From, text, this.clock.GetUtcNow());
        return await this.messageRepository.AddAsync(message, cancellationToken) switch
        {
            OrderMessageOutcome.Saved => Result.Success(),
            OrderMessageOutcome.TooMany => Result.Failure(OrderErrors.TooManyMessages),
            _ => Result.Failure(OrderErrors.MessagesClosed),
        };
    }
}
