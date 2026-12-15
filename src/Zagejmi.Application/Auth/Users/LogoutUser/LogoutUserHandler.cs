using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Tokens;
using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.Users.LogoutUser;

/// <summary>
///     Signs a user out on the server: the access token is revoked, so a copy of it (stolen or left in another
///     browser) stops working right away instead of when it expires.
/// </summary>
public class LogoutUserHandler : IHandlerRequest<LogoutUserCommand, Result>
{
    private const string Reason = "logout";

    private readonly IAccessTokenRevocations revocations;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LogoutUserHandler" /> class.
    /// </summary>
    /// <param name="revocations">The list of revoked access tokens.</param>
    public LogoutUserHandler(IAccessTokenRevocations revocations)
    {
        this.revocations = revocations;
    }

    /// <summary>
    ///     Revokes the access token the user signed out with.
    /// </summary>
    /// <param name="request">The token to revoke.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Success, or a validation failure when the token has no ID.</returns>
    public async Task<Result> Handle(LogoutUserCommand request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.JwtId))
        {
            return Result.Failure(ErrorDetail.Validation("User.TokenIdRequired", "Token nelze odvolat."));
        }

        await this.revocations.RevokeAsync(
            request.UserId,
            request.JwtId,
            request.ExpiresAt,
            Reason,
            cancellationToken);

        return Result.Success();
    }
}
