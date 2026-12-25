using System;
using System.Text;

using Microsoft.Extensions.Configuration;

namespace Zagejmi.Api.Services;

/// <summary>
///     Checks the key that signs access tokens. Whoever knows it can sign in as anyone.
/// </summary>
public static class JwtSigningKey
{
    /// <summary>
    ///     The configuration key. Deploy sets it from <c>JWT_KEY</c> in <c>.env</c>.
    /// </summary>
    public const string ConfigurationKey = "Jwt:Key";

    /// <summary>
    ///     The default shipped in <c>appsettings.json</c>; it is public, so production refuses it.
    /// </summary>
    public const string Placeholder = "A_VERY_LONG_AND_SUPER_SECRET_KEY_THAT_NOBODY_CAN_GUESS_12345!";

    private const int MinBytes = 32;

    /// <summary>
    ///     Stops the application at startup when production has no key, the public default one or a short one.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="isProduction">Whether the application runs in the Production environment.</param>
    /// <exception cref="InvalidOperationException">In production, when no safe key is configured.</exception>
    public static void EnsureSafe(IConfiguration configuration, bool isProduction)
    {
        string key = configuration[ConfigurationKey]?.Trim() ?? string.Empty;
        if (isProduction && (key == Placeholder || Encoding.UTF8.GetByteCount(key) < MinBytes))
        {
            throw new InvalidOperationException(
                $"{ConfigurationKey} (JWT_KEY) must be set to a secret value of at least {MinBytes} bytes in production.");
        }
    }
}
