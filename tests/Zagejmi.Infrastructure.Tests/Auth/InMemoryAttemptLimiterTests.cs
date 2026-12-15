using System;

using Xunit;

using Zagejmi.Application.Auth.RateLimiting;
using Zagejmi.Infrastructure.Auth.RateLimiting;

namespace Zagejmi.Infrastructure.Tests.Auth;

public sealed class InMemoryAttemptLimiterTests
{
    private static readonly RateLimitRule ThreePerMinute = new() { PermitLimit = 3, Window = TimeSpan.FromMinutes(1) };

    [Fact]
    public void Blocks_after_the_permit_limit_and_says_when_to_retry()
    {
        ManualClock clock = new();
        InMemoryAttemptLimiter limiter = new(clock);

        for (int i = 0; i < 3; i++)
        {
            Assert.True(limiter.TryAcquire("login:id:jana", ThreePerMinute).IsAllowed);
        }

        clock.Advance(TimeSpan.FromSeconds(20));
        AttemptDecision blocked = limiter.TryAcquire("login:id:jana", ThreePerMinute);

        Assert.False(blocked.IsAllowed);
        Assert.Equal(TimeSpan.FromSeconds(40), blocked.RetryAfter);
    }

    [Fact]
    public void Resets_after_the_window()
    {
        ManualClock clock = new();
        InMemoryAttemptLimiter limiter = new(clock);
        for (int i = 0; i < 4; i++)
        {
            limiter.TryAcquire("login:id:jana", ThreePerMinute);
        }

        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.True(limiter.TryAcquire("login:id:jana", ThreePerMinute).IsAllowed);
    }

    [Fact]
    public void Rejected_attempts_do_not_extend_the_window()
    {
        ManualClock clock = new();
        InMemoryAttemptLimiter limiter = new(clock);
        for (int i = 0; i < 3; i++)
        {
            limiter.TryAcquire("k", ThreePerMinute);
        }

        for (int i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(10));
            limiter.TryAcquire("k", ThreePerMinute);
        }

        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(limiter.TryAcquire("k", ThreePerMinute).IsAllowed);
    }

    [Fact]
    public void Keys_are_independent()
    {
        InMemoryAttemptLimiter limiter = new(new ManualClock());
        for (int i = 0; i < 3; i++)
        {
            limiter.TryAcquire("login:id:jana", ThreePerMinute);
        }

        Assert.False(limiter.TryAcquire("login:id:jana", ThreePerMinute).IsAllowed);
        Assert.True(limiter.TryAcquire("login:id:pepa", ThreePerMinute).IsAllowed);
    }

    [Fact]
    public void A_zero_permit_limit_turns_the_rule_off()
    {
        InMemoryAttemptLimiter limiter = new(new ManualClock());
        RateLimitRule off = new() { PermitLimit = 0, Window = TimeSpan.FromMinutes(1) };

        for (int i = 0; i < 100; i++)
        {
            Assert.True(limiter.TryAcquire("k", off).IsAllowed);
        }
    }

    [Fact]
    public void Expired_windows_are_forgotten()
    {
        ManualClock clock = new();
        InMemoryAttemptLimiter limiter = new(clock);
        for (int i = 0; i < 100; i++)
        {
            limiter.TryAcquire($"login:ip:{i}", ThreePerMinute);
        }

        clock.Advance(TimeSpan.FromMinutes(2));
        limiter.Sweep();

        Assert.Equal(0, limiter.TrackedKeys);
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow()
        {
            return this.now;
        }

        public void Advance(TimeSpan by)
        {
            this.now += by;
        }
    }
}
