using System;

namespace Zagejmi.Application.Mail;

/// <summary>
///     Says when an email that could not be sent is tried again.
/// </summary>
internal static class EmailRetry
{
    // About a day and a half in total, so an outage over a night does not lose anything.
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(8),
        TimeSpan.FromHours(24),
    ];

    /// <summary>
    ///     Gets how long to wait after another failure.
    /// </summary>
    /// <param name="earlierFailures">How many times the email failed before.</param>
    /// <returns>The delay, or <see langword="null" /> to give up.</returns>
    public static TimeSpan? DelayAfter(int earlierFailures) =>
        earlierFailures < Delays.Length ? Delays[earlierFailures] : null;
}
