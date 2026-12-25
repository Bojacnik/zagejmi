using System;

namespace Zagejmi.Infrastructure.Payments;

/// <summary>
///     Decides whether the configured Stripe key may be used. Real payments are not allowed yet, and on the public site
///     anyone could credit themselves Goins with a test card.
/// </summary>
/// <param name="IsAvailable">Whether top-ups are on.</param>
/// <param name="Problem">Why a configured key was refused, or <see langword="null" />.</param>
public sealed record StripeAccess(bool IsAvailable, string? Problem)
{
    /// <summary>
    ///     Checks the key.
    /// </summary>
    /// <param name="secretKey">The configured key.</param>
    /// <param name="isDevelopment">Whether the application runs on a developer's computer.</param>
    /// <returns>The decision.</returns>
    public static StripeAccess Check(string? secretKey, bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(secretKey))
        {
            return new StripeAccess(false, null);
        }

        bool isTestKey = secretKey.StartsWith("sk_test_", StringComparison.Ordinal)
                         || secretKey.StartsWith("rk_test_", StringComparison.Ordinal);
        if (!isTestKey)
        {
            return new StripeAccess(false, "Stripe:SecretKey is not a test key. Real payments are not allowed yet.");
        }

        return isDevelopment
            ? new StripeAccess(true, null)
            : new StripeAccess(false, "Stripe:SecretKey is a test key outside Development, where anyone could get Goins for free.");
    }
}
