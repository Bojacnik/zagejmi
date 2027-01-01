namespace Zagejmi.Api.Models;

/// <summary>
///     The body of an account deletion.
/// </summary>
/// <param name="Password">The user's password, entered again to confirm.</param>
/// <param name="ForfeitGoins">Confirms that bought, earned and pending Goins are lost; needed only when there are any.</param>
public sealed record DeleteUserRequest(string Password, bool ForfeitGoins = false);
