using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Shared;

namespace Zagejmi.Application.Orders.Messages;

/// <summary>
///     The user saw messages of their orders.
/// </summary>
/// <param name="UserId">The signed-in user.</param>
/// <param name="Reader">The side the user reads as.</param>
/// <param name="MessageIds">The messages that were shown.</param>
public sealed record ReadOrderMessagesCommand(Guid UserId, OrderRole Reader, IReadOnlyCollection<Guid> MessageIds);

/// <summary>
///     Marks messages as seen, so the next one asks for an email again. Messages of other people's orders are ignored.
/// </summary>
public sealed class ReadOrderMessagesHandler : IHandlerRequest<ReadOrderMessagesCommand, Result>
{
    private readonly IProfileRepository profileRepository;
    private readonly IOrderMessageRepository messageRepository;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ReadOrderMessagesHandler" /> class.
    /// </summary>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="messageRepository">The message repository.</param>
    /// <param name="clock">The clock.</param>
    public ReadOrderMessagesHandler(
        IProfileRepository profileRepository,
        IOrderMessageRepository messageRepository,
        TimeProvider clock)
    {
        this.profileRepository = profileRepository;
        this.messageRepository = messageRepository;
        this.clock = clock;
    }

    /// <inheritdoc />
    public async Task<Result> Handle(ReadOrderMessagesCommand request, CancellationToken cancellationToken = default)
    {
        if (request.MessageIds.Count > 0
            && await this.profileRepository.GetSideProfileIdAsync(request.UserId, request.Reader, cancellationToken) is { } profileId)
        {
            await this.messageRepository.MarkReadAsync(
                request.MessageIds, request.Reader, profileId, this.clock.GetUtcNow(), cancellationToken);
        }

        return Result.Success();
    }
}
