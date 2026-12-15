using System;

namespace Zagejmi.Application.Auth.RateLimiting;

/// <summary>
///     Counts attempts per key and says whether another one is allowed.
/// </summary>
public interface IAttemptLimiter
{
    /// <summary>
    ///     Records an attempt for the key if the rule still allows it.
    /// </summary>
    /// <param name="key">What is being limited, e.g. <c>login:id:jana</c>.</param>
    /// <param name="rule">The limit.</param>
    /// <returns>Whether the attempt may go ahead, and if not, when to retry.</returns>
    AttemptDecision TryAcquire(string key, RateLimitRule rule);
}

/// <summary>
///     The outcome of <see cref="IAttemptLimiter.TryAcquire" />.
/// </summary>
/// <param name="IsAllowed">Whether the attempt may go ahead.</param>
/// <param name="RetryAfter">How long until the next attempt is allowed (zero when allowed).</param>
public readonly record struct AttemptDecision(bool IsAllowed, TimeSpan RetryAfter)
{
    /// <summary>
    ///     Gets an allowed attempt.
    /// </summary>
    public static AttemptDecision Allowed => new(true, TimeSpan.Zero);

    /// <summary>
    ///     Creates a rejected attempt.
    /// </summary>
    /// <param name="retryAfter">How long until the next attempt is allowed.</param>
    /// <returns>The decision.</returns>
    public static AttemptDecision Rejected(TimeSpan retryAfter)
    {
        return new AttemptDecision(false, retryAfter);
    }
}
