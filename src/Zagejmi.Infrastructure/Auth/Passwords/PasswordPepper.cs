using System;

using Microsoft.Extensions.Configuration;

namespace Zagejmi.Infrastructure.Auth.Passwords;

/// <summary>
///     Reads the password pepper (a server-side secret mixed into every password hash) from configuration.
/// </summary>
public static class PasswordPepper
{
    /// <summary>
    ///     The configuration key of the pepper. Deploy sets it from <c>PASSWORD_PEPPER</c> in <c>.env</c>.
    /// </summary>
    public const string ConfigurationKey = "Auth:Secrets:Zagejmi:Pepper";

    /// <summary>
    ///     The placeholder shipped in <c>appsettings.json</c>; it is not a secret, so production refuses it.
    /// </summary>
    public const string Placeholder = "REPLACE_ME_WITH_A_RANDOM_STRING_OF_AT_LEAST_32_CHARACTERS";

    private const string DevelopmentFallback = "zagejmi-development-pepper-not-for-production";

    /// <summary>
    ///     Returns the configured pepper. In production a missing, empty or placeholder pepper stops the application at
    ///     startup; elsewhere a fixed development pepper is used instead, so local runs and tests need no setup.
    /// </summary>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="isProduction">Whether the application runs in the Production environment.</param>
    /// <returns>The pepper.</returns>
    /// <exception cref="InvalidOperationException">In production, when no real pepper is configured.</exception>
    public static string Read(IConfiguration configuration, bool isProduction)
    {
        string? pepper = configuration[ConfigurationKey];
        bool missing = string.IsNullOrWhiteSpace(pepper);

        if (isProduction && (missing || pepper == Placeholder))
        {
            throw new InvalidOperationException(
                $"{ConfigurationKey} (PASSWORD_PEPPER) must be set to a secret value in production.");
        }

        return missing ? DevelopmentFallback : pepper!;
    }
}
