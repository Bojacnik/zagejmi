using System;
using System.Security.Cryptography;
using System.Text;

using Konscious.Security.Cryptography;

using Zagejmi.Application.Auth.Passwords;

namespace Zagejmi.Infrastructure.Auth.Passwords;

/// <summary>
///     Argon2id password hasher with a server-side pepper.
/// </summary>
/// <remarks>
///     Stored formats:
///     <list type="bullet">
///         <item><c>v2$</c> + Base64(salt[16] + hash[16]): the pepper is the Argon2 secret (<c>KnownSecret</c>).</item>
///         <item>Base64(salt[16] + hash[16]) without a prefix: legacy, unpeppered. Still verifies, and
///         <see cref="NeedsRehash" /> asks the caller to replace it after a successful sign-in.</item>
///     </list>
///     The pepper cannot be rotated: changing it invalidates every <c>v2</c> hash.
/// </remarks>
public sealed class Argon2PasswordHasher : IPasswordHasher
{
    private const string CurrentPrefix = "v2$";
    private const int SaltSize = 16;
    private const int HashSize = 16;

    private readonly byte[] pepper;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Argon2PasswordHasher" /> class.
    /// </summary>
    /// <param name="pepper">The server-side secret mixed into every new hash.</param>
    /// <exception cref="ArgumentException">When the pepper is empty.</exception>
    public Argon2PasswordHasher(string pepper)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pepper);
        this.pepper = Encoding.UTF8.GetBytes(pepper);
    }

    /// <inheritdoc />
    public string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = Compute(password, salt, this.pepper);

        byte[] result = new byte[SaltSize + HashSize];
        salt.CopyTo(result, 0);
        hash.CopyTo(result, SaltSize);

        return CurrentPrefix + Convert.ToBase64String(result);
    }

    /// <inheritdoc />
    public bool Verify(string passwordHash, string password)
    {
        bool peppered = passwordHash.StartsWith(CurrentPrefix, StringComparison.Ordinal);
        string encoded = peppered ? passwordHash[CurrentPrefix.Length..] : passwordHash;

        byte[] stored;
        try
        {
            stored = Convert.FromBase64String(encoded);
        }
        catch (FormatException)
        {
            return false;
        }

        if (stored.Length != SaltSize + HashSize)
        {
            return false;
        }

        byte[] computed = Compute(password, stored.AsSpan(0, SaltSize).ToArray(), peppered ? this.pepper : null);
        return CryptographicOperations.FixedTimeEquals(computed, stored.AsSpan(SaltSize));
    }

    /// <inheritdoc />
    public bool NeedsRehash(string passwordHash)
    {
        return !passwordHash.StartsWith(CurrentPrefix, StringComparison.Ordinal);
    }

    private static byte[] Compute(string password, byte[] salt, byte[]? pepper)
    {
        using Argon2id argon = new(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            Iterations = 4,
            MemorySize = 1024 * 16,
            DegreeOfParallelism = 2,
        };

        if (pepper is not null)
        {
            argon.KnownSecret = pepper;
        }

        return argon.GetBytes(HashSize);
    }
}
