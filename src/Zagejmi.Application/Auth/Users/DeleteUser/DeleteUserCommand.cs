using System;

namespace Zagejmi.Application.Auth.Users.DeleteUser;

/// <summary>
///     Command to delete a user account.
/// </summary>
public sealed class DeleteUserCommand
{
    /// <summary>
    ///     Gets the identifier of the user to delete.
    /// </summary>
    public Guid Id { get; init; }

    /// <summary>
    ///     Gets the user's password, entered again to confirm the deletion.
    /// </summary>
    public string Password { get; init; } = string.Empty;

    /// <summary>
    ///     Gets a value indicating whether the user knows that Goins earned as a player are lost.
    /// </summary>
    public bool ForfeitEarnings { get; init; }
}
