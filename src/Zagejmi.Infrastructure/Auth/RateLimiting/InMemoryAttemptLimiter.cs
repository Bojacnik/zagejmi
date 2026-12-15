using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

using Zagejmi.Application.Auth.RateLimiting;

namespace Zagejmi.Infrastructure.Auth.RateLimiting;

/// <summary>
///     Fixed-window attempt counter kept in memory. Enough for the single production instance; counters reset on restart.
/// </summary>
public sealed class InMemoryAttemptLimiter : IAttemptLimiter
{
    private const int SweepEvery = 1024;

    private readonly ConcurrentDictionary<string, Window> windows = new(StringComparer.Ordinal);
    private readonly TimeProvider timeProvider;
    private int acquisitionsSinceSweep;

    /// <summary>
    ///     Initializes a new instance of the <see cref="InMemoryAttemptLimiter" /> class.
    /// </summary>
    /// <param name="timeProvider">The clock.</param>
    public InMemoryAttemptLimiter(TimeProvider timeProvider)
    {
        this.timeProvider = timeProvider;
    }

    /// <summary>
    ///     Gets how many keys are currently tracked.
    /// </summary>
    public int TrackedKeys => this.windows.Count;

    /// <inheritdoc />
    public AttemptDecision TryAcquire(string key, RateLimitRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.PermitLimit <= 0 || rule.Window <= TimeSpan.Zero)
        {
            return AttemptDecision.Allowed;
        }

        if (Interlocked.Increment(ref this.acquisitionsSinceSweep) >= SweepEvery)
        {
            Interlocked.Exchange(ref this.acquisitionsSinceSweep, 0);
            this.Sweep();
        }

        DateTimeOffset now = this.timeProvider.GetUtcNow();
        Window window = this.windows.GetOrAdd(key, _ => new Window());
        lock (window)
        {
            if (window.Count == 0 || now >= window.EndsAt)
            {
                window.EndsAt = now + rule.Window;
                window.Count = 0;
            }

            if (window.Count >= rule.PermitLimit)
            {
                return AttemptDecision.Rejected(window.EndsAt - now);
            }

            window.Count++;
            return AttemptDecision.Allowed;
        }
    }

    /// <summary>
    ///     Forgets windows that have ended, so the dictionary does not grow without bound.
    /// </summary>
    public void Sweep()
    {
        DateTimeOffset now = this.timeProvider.GetUtcNow();
        foreach (KeyValuePair<string, Window> entry in this.windows)
        {
            lock (entry.Value)
            {
                if (now >= entry.Value.EndsAt)
                {
                    // Only removes the entry if it is still this window; a concurrent GetOrAdd keeps working on it
                    // at worst one more attempt, which then starts a fresh window anyway.
                    this.windows.TryRemove(entry);
                }
            }
        }
    }

    private sealed class Window
    {
        public DateTimeOffset EndsAt { get; set; }

        public int Count { get; set; }
    }
}
