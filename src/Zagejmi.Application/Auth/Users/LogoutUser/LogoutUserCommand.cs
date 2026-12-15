using System;

namespace Zagejmi.Application.Auth.Users.LogoutUser;

/// <summary>
///     Signs out the session of one access token (taken from the already validated token).
/// </summary>
/// <param name="UserId">The user the token was issued to (<c>sub</c>).</param>
/// <param name="JwtId">The token's ID (<c>jti</c>).</param>
/// <param name="ExpiresAt">The token's expiry (<c>exp</c>).</param>
public sealed record LogoutUserCommand(Guid UserId, string JwtId, DateTimeOffset ExpiresAt);
