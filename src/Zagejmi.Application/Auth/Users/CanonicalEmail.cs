using System;

namespace Zagejmi.Application.Auth.Users;

/// <summary>
///     Folds the spellings of one mailbox into one value, so a sign-up bonus can be limited per mailbox.
/// </summary>
/// <remarks>
///     The users migration <c>AddCaseInsensitiveIdentityAndBonusClaims</c> repeats these rules in SQL to backfill
///     existing users; keep both in step.
/// </remarks>
public static class CanonicalEmail
{
    /// <summary>
    ///     Lowercases the email, drops a <c>+tag</c> from the local part and, for Gmail (including googlemail.com,
    ///     folded to gmail.com), the dots in the local part. The value is for comparison only, never for sending.
    /// </summary>
    /// <param name="email">The email as the user entered it.</param>
    /// <returns>The canonical email.</returns>
    public static string For(string email)
    {
        ArgumentNullException.ThrowIfNull(email);

        string normalized = email.Trim().ToLowerInvariant();
        int at = normalized.LastIndexOf('@');
        if (at < 0)
        {
            return normalized;
        }

        string local = normalized[..at];
        string domain = normalized[(at + 1)..];

        int plus = local.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            local = local[..plus];
        }

        if (domain is "gmail.com" or "googlemail.com")
        {
            local = local.Replace(".", string.Empty, StringComparison.Ordinal);
            domain = "gmail.com";
        }

        return $"{local}@{domain}";
    }
}
