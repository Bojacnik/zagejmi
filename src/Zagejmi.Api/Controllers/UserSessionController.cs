using System;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Zagejmi.Api.Extensions;
using Zagejmi.Application.Auth.Users.LogoutUser;
using Zagejmi.Shared;

namespace Zagejmi.Api.Controllers;

/// <summary>
///     Ends the API session of the signed-in user (sign-in itself is <c>POST api/v1/user/login</c>).
/// </summary>
[ApiController]
[Route("api/v1/user")]
public class UserSessionController : ControllerBase
{
    private readonly LogoutUserHandler logoutUserHandler;

    /// <summary>
    ///     Initializes a new instance of the <see cref="UserSessionController" /> class.
    /// </summary>
    /// <param name="logoutUserHandler">Handler for signing out.</param>
    public UserSessionController(LogoutUserHandler logoutUserHandler)
    {
        this.logoutUserHandler = logoutUserHandler;
    }

    /// <summary>
    ///     Signs out: the access token this request was made with is revoked and rejected from now on.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>204 on success.</returns>
    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        string? subject = this.User.FindFirstValue(ClaimTypes.NameIdentifier)
                          ?? this.User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        string? jwtId = this.User.FindFirstValue(JwtRegisteredClaimNames.Jti);
        string? expires = this.User.FindFirstValue(JwtRegisteredClaimNames.Exp);

        if (!Guid.TryParse(subject, out Guid userId) ||
            jwtId is null ||
            !long.TryParse(expires, NumberStyles.Integer, CultureInfo.InvariantCulture, out long expiresUnix))
        {
            return this.Unauthorized();
        }

        Result result = await this.logoutUserHandler.Handle(
            new LogoutUserCommand(userId, jwtId, DateTimeOffset.FromUnixTimeSeconds(expiresUnix)),
            cancellationToken);

        return result.IsSuccess ? this.NoContent() : this.Error(result.Error!);
    }
}
