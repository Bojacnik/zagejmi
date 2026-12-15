namespace Zagejmi.Application.Auth.Passwords;

/// <summary>
///     Hashes and verifies user passwords.
/// </summary>
public interface IPasswordHasher
{
    /// <summary>
    ///     Hashes a plain text password.
    /// </summary>
    /// <param name="password">The plain text password.</param>
    /// <returns>The encoded hash, including the salt.</returns>
    string Hash(string password);

    /// <summary>
    ///     Verifies a plain text password against an encoded hash.
    /// </summary>
    /// <param name="passwordHash">The encoded hash produced by <see cref="Hash" />.</param>
    /// <param name="password">The plain text password.</param>
    /// <returns><see langword="true" /> when the password matches; otherwise <see langword="false" />.</returns>
    bool Verify(string passwordHash, string password);

    /// <summary>
    ///     Tells whether an encoded hash uses an outdated format (for example one without the pepper) and should be
    ///     replaced by a fresh <see cref="Hash" /> of the password once it has been verified.
    /// </summary>
    /// <param name="passwordHash">The stored encoded hash.</param>
    /// <returns><see langword="true" /> when the hash should be upgraded.</returns>
    bool NeedsRehash(string passwordHash);
}
