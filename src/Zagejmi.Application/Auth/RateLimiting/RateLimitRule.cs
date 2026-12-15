using System;

namespace Zagejmi.Application.Auth.RateLimiting;

/// <summary>
///     At most <see cref="PermitLimit" /> attempts per <see cref="Window" /> for one key (fixed window that starts with
///     the first attempt).
/// </summary>
public sealed class RateLimitRule
{
    /// <summary>
    ///     Gets or sets how many attempts are allowed per window. 0 or less turns the rule off.
    /// </summary>
    public int PermitLimit { get; set; }

    /// <summary>
    ///     Gets or sets the length of the window.
    /// </summary>
    public TimeSpan Window { get; set; }
}
