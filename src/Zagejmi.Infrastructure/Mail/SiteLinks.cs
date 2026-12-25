using System;

using Microsoft.Extensions.Options;

using Zagejmi.Application.Mail.Abstractions;

namespace Zagejmi.Infrastructure.Mail;

/// <summary>
///     Builds links from the configured public address (<c>EmailVerification:PublicBaseUrl</c>).
/// </summary>
public sealed class SiteLinks : ISiteLinks
{
    private readonly EmailVerificationOptions options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SiteLinks" /> class.
    /// </summary>
    /// <param name="options">The options holding the public address.</param>
    public SiteLinks(IOptions<EmailVerificationOptions> options)
    {
        this.options = options.Value;
    }

    /// <inheritdoc />
    public string To(string path)
    {
        return string.IsNullOrWhiteSpace(this.options.PublicBaseUrl)
            ? throw new InvalidOperationException("EmailVerification:PublicBaseUrl is not configured.")
            : this.options.PublicBaseUrl.TrimEnd('/') + path;
    }
}
