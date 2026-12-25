namespace Zagejmi.Api.Models;

/// <summary>
///     The body of an account deletion.
/// </summary>
/// <param name="Password">The user's password, entered again to confirm.</param>
public sealed record DeleteUserRequest(string Password);
