namespace Zagejmi.Api.Models;

/// <summary>
///     The body of an account deletion.
/// </summary>
/// <param name="Password">The user's password, entered again to confirm.</param>
/// <param name="ForfeitEarnings">Confirms that Goins earned as a player are lost; needed only when there are any.</param>
public sealed record DeleteUserRequest(string Password, bool ForfeitEarnings = false);
