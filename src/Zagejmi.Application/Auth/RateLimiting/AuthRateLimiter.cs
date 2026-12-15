using System;
using System.Globalization;

using Microsoft.Extensions.Options;

using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.RateLimiting;

/// <summary>
///     Applies <see cref="AuthRateLimitOptions" /> inside the sign-in, registration and resend handlers. Living in the
///     handlers, the limits hold for the API and for the Blazor pages, which call the handlers directly. When the client
///     address is unknown, only the per-identifier and per-email limits apply, so such clients do not share one bucket.
/// </summary>
public sealed class AuthRateLimiter
{
    /// <summary>
    ///     The error code of a rejected sign-in.
    /// </summary>
    public const string TooManyLoginAttemptsCode = "User.TooManyLoginAttempts";

    /// <summary>
    ///     The error code of a rejected registration.
    /// </summary>
    public const string TooManyRegistrationsCode = "User.TooManyRegistrations";

    /// <summary>
    ///     The error code of a rejected verification email.
    /// </summary>
    public const string TooManyVerificationEmailsCode = "User.TooManyVerificationEmails";

    private readonly IAttemptLimiter limiter;
    private readonly IClientAddressAccessor clientAddress;
    private readonly AuthRateLimitOptions options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AuthRateLimiter" /> class.
    /// </summary>
    /// <param name="limiter">Counts the attempts.</param>
    /// <param name="clientAddress">The client IP address.</param>
    /// <param name="options">The limits.</param>
    public AuthRateLimiter(
        IAttemptLimiter limiter,
        IClientAddressAccessor clientAddress,
        IOptions<AuthRateLimitOptions> options)
    {
        this.limiter = limiter;
        this.clientAddress = clientAddress;
        this.options = options.Value;
    }

    /// <summary>
    ///     Writes a wait time the way the error messages use it, e.g. <c>45 s</c> or <c>2 min</c>.
    /// </summary>
    /// <param name="retryAfter">The wait time.</param>
    /// <returns>The text.</returns>
    public static string FormatRetryAfter(TimeSpan retryAfter)
    {
        return retryAfter < TimeSpan.FromMinutes(1)
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))} s")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)Math.Ceiling(retryAfter.TotalMinutes)} min");
    }

    /// <summary>
    ///     Records a sign-in attempt, per client address and per identifier.
    /// </summary>
    /// <param name="identifier">The user name or email being signed in to.</param>
    /// <returns><see langword="null" /> when allowed, otherwise the error to return.</returns>
    public ErrorDetail? TryLogin(string identifier)
    {
        return this.Check(
                   "login:ip:",
                   this.clientAddress.ClientAddress,
                   this.options.LoginPerClientAddress,
                   TooManyLoginAttemptsCode,
                   "Příliš mnoho pokusů o přihlášení.")
               ?? this.Check(
                   "login:id:",
                   Normalize(identifier),
                   this.options.LoginPerIdentifier,
                   TooManyLoginAttemptsCode,
                   "Příliš mnoho pokusů o přihlášení k tomuto účtu.");
    }

    /// <summary>
    ///     Records a registration attempt per client address.
    /// </summary>
    /// <returns><see langword="null" /> when allowed, otherwise the error to return.</returns>
    public ErrorDetail? TryRegister()
    {
        return this.Check(
            "register:ip:",
            this.clientAddress.ClientAddress,
            this.options.RegistrationPerClientAddress,
            TooManyRegistrationsCode,
            "Z vaší adresy vzniklo příliš mnoho registrací.");
    }

    /// <summary>
    ///     Records a request to resend a verification email per client address.
    /// </summary>
    /// <returns><see langword="null" /> when allowed, otherwise the error to return.</returns>
    public ErrorDetail? TryResendVerificationEmail()
    {
        return this.Check(
            "verify-mail:ip:",
            this.clientAddress.ClientAddress,
            this.options.VerificationEmailPerClientAddress,
            TooManyVerificationEmailsCode,
            "Příliš mnoho žádostí o ověřovací e-mail.");
    }

    /// <summary>
    ///     Records a verification email to the address (from registration or resending).
    /// </summary>
    /// <param name="email">The target address.</param>
    /// <returns><see langword="null" /> when allowed, otherwise the error to return.</returns>
    public ErrorDetail? TrySendVerificationEmail(string email)
    {
        return this.Check(
            "verify-mail:to:",
            Normalize(email),
            this.options.VerificationEmailPerAddress,
            TooManyVerificationEmailsCode,
            "Na tuto e-mailovou adresu jsme poslali příliš mnoho ověřovacích e-mailů.");
    }

    private static string Normalize(string value)
    {
        return value.Trim().ToLowerInvariant();
    }

    private ErrorDetail? Check(string prefix, string? key, RateLimitRule rule, string code, string message)
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        AttemptDecision decision = this.limiter.TryAcquire(prefix + key, rule);
        return decision.IsAllowed
            ? null
            : ErrorDetail.TooManyRequests(
                code,
                $"{message} Zkuste to znovu za {FormatRetryAfter(decision.RetryAfter)}.",
                decision.RetryAfter);
    }
}
