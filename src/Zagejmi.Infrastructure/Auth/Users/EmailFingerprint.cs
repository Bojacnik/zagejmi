using System;
using System.Security.Cryptography;
using System.Text;

using Zagejmi.Application.Auth.Users.Abstractions;

namespace Zagejmi.Infrastructure.Auth.Users;

/// <summary>
///     Implements <see cref="IEmailFingerprint" /> with a keyed hash. Without the key, which is derived from the password
///     pepper, nobody can find out whether a known address is stored.
/// </summary>
public sealed class EmailFingerprint : IEmailFingerprint
{
    private const string Version = "h1:";

    private readonly byte[] key;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EmailFingerprint" /> class.
    /// </summary>
    /// <param name="pepper">The server's password pepper.</param>
    public EmailFingerprint(string pepper)
    {
        this.key = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Encoding.UTF8.GetBytes(pepper),
            32,
            info: Encoding.UTF8.GetBytes("email-fingerprint"));
    }

    /// <inheritdoc />
    public string Of(string canonicalEmail) =>
        Version + Convert.ToHexStringLower(HMACSHA256.HashData(this.key, Encoding.UTF8.GetBytes(canonicalEmail)));
}
