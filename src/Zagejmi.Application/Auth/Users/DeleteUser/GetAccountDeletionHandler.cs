using System;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.Users.DeleteUser;

/// <summary>
///     Tells a user what deleting their account costs them, before they do it.
/// </summary>
public sealed class GetAccountDeletionHandler : IHandlerRequest<Guid, Result<AccountDeletionSummary>>
{
    private readonly IUserRepository userRepository;
    private readonly AccountDeletionCheck deletionCheck;

    /// <summary>
    ///     Initializes a new instance of the <see cref="GetAccountDeletionHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="deletionCheck">Counts what the user loses.</param>
    public GetAccountDeletionHandler(IUserRepository userRepository, AccountDeletionCheck deletionCheck)
    {
        this.userRepository = userRepository;
        this.deletionCheck = deletionCheck;
    }

    /// <inheritdoc />
    public async Task<Result<AccountDeletionSummary>> Handle(Guid request, CancellationToken cancellationToken = default)
    {
        if (await this.userRepository.GetByIdAsync(request, cancellationToken) is null)
        {
            return Result<AccountDeletionSummary>.Failure(ErrorDetail.NotFound(nameof(User), request));
        }

        return Result<AccountDeletionSummary>.Success(await this.deletionCheck.GetAsync(request, cancellationToken));
    }
}
