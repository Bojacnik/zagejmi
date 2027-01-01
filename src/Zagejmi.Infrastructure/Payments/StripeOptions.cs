using System;

namespace Zagejmi.Infrastructure.Payments;

/// <summary>
///     Access to Stripe (configuration section <c>Stripe</c>). The keys never belong into the repository: use
///     <c>dotnet user-secrets</c> or environment variables.
/// </summary>
public sealed class StripeOptions
{
    /// <summary>
    ///     The configuration section name.
    /// </summary>
    public const string SectionName = "Stripe";

    /// <summary>
    ///     Gets or sets the secret key; empty turns top-ups off. Only test keys in Development are accepted.
    /// </summary>
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the signing secret of the webhook; empty rejects all messages. Top-ups work without it, only a
    ///     little slower for a customer who does not return to the site.
    /// </summary>
    public string WebhookSecret { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the address of the API.
    /// </summary>
    public Uri ApiBaseUrl { get; set; } = new("https://api.stripe.com/");
}
