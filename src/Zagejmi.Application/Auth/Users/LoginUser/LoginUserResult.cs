using System;

namespace Zagejmi.Application.Auth.Users.LoginUser;

/// <summary>
///     The token issued to a user after a successful sign-in.
/// </summary>
/// <param name="UserId">The ID of the signed-in user.</param>
/// <param name="AccessToken">The JWT access token; signing out revokes it.</param>
public sealed record LoginUserResult(Guid UserId, string AccessToken);
