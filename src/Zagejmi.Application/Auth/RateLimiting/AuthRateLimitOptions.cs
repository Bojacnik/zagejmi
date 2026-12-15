using System;

namespace Zagejmi.Application.Auth.RateLimiting;

/// <summary>
///     Limits on sign-in, registration and verification emails (configuration section <c>RateLimiting</c>). They guard
///     against online password guessing, exhausting the server with Argon2 hashing and flooding a mailbox.
/// </summary>
public sealed class AuthRateLimitOptions
{
    /// <summary>
    ///     The configuration section name.
    /// </summary>
    public const string SectionName = "RateLimiting";

    /// <summary>
    ///     Gets or sets the sign-in attempts per user name or email, from any address.
    /// </summary>
    public RateLimitRule LoginPerIdentifier { get; set; } = new() { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) };

    /// <summary>
    ///     Gets or sets the sign-in attempts per client IP address, for any account.
    /// </summary>
    public RateLimitRule LoginPerClientAddress { get; set; } = new() { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) };

    /// <summary>
    ///     Gets or sets the registrations per client IP address.
    /// </summary>
    public RateLimitRule RegistrationPerClientAddress { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromHours(1) };

    /// <summary>
    ///     Gets or sets the verification emails per target address, from registration and resending together.
    /// </summary>
    public RateLimitRule VerificationEmailPerAddress { get; set; } = new() { PermitLimit = 3, Window = TimeSpan.FromHours(1) };

    /// <summary>
    ///     Gets or sets the requests to resend a verification email per client IP address.
    /// </summary>
    public RateLimitRule VerificationEmailPerClientAddress { get; set; } = new() { PermitLimit = 10, Window = TimeSpan.FromHours(1) };
}
