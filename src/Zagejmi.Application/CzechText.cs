using System;
using System.Globalization;

namespace Zagejmi.Application;

/// <summary>
///     Czech wording of amounts and times, shared by the pages, error messages and emails.
/// </summary>
public static class CzechText
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    private static readonly TimeZoneInfo? PragueTimeZone =
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Prague", out TimeZoneInfo? zone) ? zone : null;

    /// <summary>
    ///     Formats an amount with the correct plural: 1 Goin, 3 Goiny, 5 Goinů.
    /// </summary>
    /// <param name="amount">The amount.</param>
    /// <returns>For example „1 250 Goinů“.</returns>
    public static string Goins(long amount) => $"{amount.ToString("N0", Czech)} {GoinUnit(amount)}";

    /// <summary>
    ///     Gets the plural of "Goin" that belongs to an amount.
    /// </summary>
    /// <param name="amount">The amount.</param>
    /// <returns>„Goin“, „Goiny“ or „Goinů“.</returns>
    public static string GoinUnit(long amount)
    {
        long abs = Math.Abs(amount);
        return abs == 1 ? "Goin" : abs is >= 2 and <= 4 ? "Goiny" : "Goinů";
    }

    /// <summary>
    ///     Converts a time to Czech local time.
    /// </summary>
    /// <param name="value">The time.</param>
    /// <returns>The same moment in Prague (UTC when the system has no time zone data).</returns>
    public static DateTimeOffset InPragueTime(DateTimeOffset value) =>
        PragueTimeZone is null ? value.ToUniversalTime() : TimeZoneInfo.ConvertTime(value, PragueTimeZone);

    /// <summary>
    ///     Formats a time in Czech local time.
    /// </summary>
    /// <param name="value">The time.</param>
    /// <returns>For example „27. 12. 2026 15:45“.</returns>
    public static string When(DateTimeOffset value) => InPragueTime(value).ToString("d. M. yyyy H:mm", Czech);
}
