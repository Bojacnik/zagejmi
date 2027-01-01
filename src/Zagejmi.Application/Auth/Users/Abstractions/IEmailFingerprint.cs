namespace Zagejmi.Application.Auth.Users.Abstractions;

/// <summary>
///     Turns a mailbox into a value that recognises it again but does not tell which mailbox it is.
/// </summary>
public interface IEmailFingerprint
{
    /// <summary>
    ///     Gets the fingerprint of a mailbox.
    /// </summary>
    /// <param name="canonicalEmail">The email as <see cref="CanonicalEmail.For" /> returns it.</param>
    /// <returns>The same text for the same mailbox, without the address in it.</returns>
    string Of(string canonicalEmail);
}
