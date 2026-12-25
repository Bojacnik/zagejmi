using System;
using System.Collections.Generic;

using Zagejmi.Api.Models;
using Zagejmi.Application.Profiles;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Games;
using Zagejmi.Domain.Orders;
using Zagejmi.Domain.Profiles;

namespace Zagejmi.Api.Localization;

/// <summary>
///     Czech display texts that depend on the user's grammatical gender. Keep all gendered wording here so pages never
///     build "Hráč/Hráčka" or "Zákazník/Zákaznice" themselves (and so a future translation has a single place to start).
/// </summary>
public static class CzechLabels
{
    private static readonly TimeZoneInfo? PragueTimeZone =
        TimeZoneInfo.TryFindSystemTimeZoneById("Europe/Prague", out TimeZoneInfo? zone) ? zone : null;

    /// <summary>
    ///     Compares a player's rank with the visitor's own, for example "Diamond, o 2 ranky výš než ty".
    /// </summary>
    /// <param name="rank">The player's rank.</param>
    /// <param name="mine">The visitor's rank in the same game.</param>
    /// <returns>The text.</returns>
    public static string RankAgainstMine(GameRank rank, GameRank mine)
    {
        ArgumentNullException.ThrowIfNull(rank);
        ArgumentNullException.ThrowIfNull(mine);
        int steps = Math.Abs(rank.Order - mine.Order);
        string unit = steps switch { 1 => "rank", <= 4 => "ranky", _ => "ranků" };
        return steps == 0
            ? $"{rank.Name}, stejně jako ty"
            : $"{rank.Name}, o {steps} {unit} {(rank.Order > mine.Order ? "výš" : "níž")} než ty";
    }

    /// <summary>
    ///     Gets the role name, e.g. "Hráč" / "Hráčka" or "Zákazník" / "Zákaznice".
    /// </summary>
    /// <param name="type">The profile type.</param>
    /// <param name="gender">The grammatical gender of the user.</param>
    /// <returns>The Czech role name.</returns>
    public static string Role(ProfileType type, GrammaticalGender gender)
    {
        bool feminine = gender == GrammaticalGender.Feminine;
        return type switch
        {
            ProfileType.Player => feminine ? "Hráčka" : "Hráč",
            _ => feminine ? "Zákaznice" : "Zákazník",
        };
    }

    /// <summary>
    ///     Gets the role name for a page or person whose gender is not known (e.g. listing headings): "Hráči" / "Zákazníci".
    /// </summary>
    /// <param name="type">The profile type.</param>
    /// <returns>The plural Czech role name.</returns>
    public static string RolePlural(ProfileType type)
    {
        return type == ProfileType.Player ? "Hráči" : "Zákazníci";
    }

    /// <summary>
    ///     Gets the Czech name of a gender option.
    /// </summary>
    /// <param name="gender">The gender.</param>
    /// <returns>The Czech label.</returns>
    public static string GenderLabel(Gender gender)
    {
        return gender switch
        {
            Gender.Male => "Muž",
            Gender.Female => "Žena",
            Gender.Other => "Jiné",
            _ => "Nechci uvádět",
        };
    }

    /// <summary>
    ///     Gets the Czech name of a grammatical gender option.
    /// </summary>
    /// <param name="gender">The grammatical gender.</param>
    /// <returns>The Czech label.</returns>
    public static string GrammaticalGenderLabel(GrammaticalGender gender)
    {
        return gender == GrammaticalGender.Feminine
            ? "Ženský rod (např. „Hráčka“, „byla jsi“)"
            : "Mužský rod (např. „Hráč“, „byl jsi“)";
    }

    /// <summary>
    ///     Formats an amount of Goins with the correct Czech plural: 1 Goin, 2 Goiny, 5 Goinů, 1 250 Goinů.
    /// </summary>
    /// <param name="amount">The amount (may be negative, e.g. in a history).</param>
    /// <returns>For example „199 Goinů“.</returns>
    public static string Goins(long amount)
    {
        return $"{amount:N0} {GoinUnit(amount)}";
    }

    /// <summary>
    ///     Formats a change of a balance: like <see cref="Goins" />, with a plus sign for an increase.
    /// </summary>
    /// <param name="amount">The change.</param>
    /// <returns>For example „+199 Goinů“ or „-20 Goinů“.</returns>
    public static string SignedGoins(long amount)
    {
        return amount > 0 ? $"+{Goins(amount)}" : Goins(amount);
    }

    /// <summary>
    ///     Gets the Czech form of the word "Goin" that goes with an amount: Goin, Goiny or Goinů.
    /// </summary>
    /// <param name="amount">The amount.</param>
    /// <returns>The word.</returns>
    public static string GoinUnit(long amount)
    {
        long abs = Math.Abs(amount);
        return abs == 1 ? "Goin" : abs is >= 2 and <= 4 ? "Goiny" : "Goinů";
    }

    /// <summary>
    ///     Gets the Czech name of an order state.
    /// </summary>
    /// <param name="status">The state.</param>
    /// <returns>For example „Čeká na přijetí“.</returns>
    public static string OrderStatus(OrderStatus status) => status switch
    {
        Domain.Orders.OrderStatus.Pending => "Čeká na přijetí",
        Domain.Orders.OrderStatus.Active => "Probíhá",
        Domain.Orders.OrderStatus.Finished => "Čeká na potvrzení",
        Domain.Orders.OrderStatus.Disputed => "Řeší se problém",
        Domain.Orders.OrderStatus.Completed => "Dokončeno",
        Domain.Orders.OrderStatus.Cancelled => "Zrušeno",
        _ => status.ToString(),
    };

    /// <summary>
    ///     Gets the Czech description of how a player ended an order.
    /// </summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>The description.</returns>
    public static string OrderOutcome(OrderOutcome outcome) => outcome switch
    {
        Domain.Orders.OrderOutcome.Delivered => "Služba proběhla",
        Domain.Orders.OrderOutcome.CustomerNoShow => "Bez účasti zákazníka",
        _ => outcome.ToString(),
    };

    /// <summary>
    ///     Gets the Czech reason of a cancelled order.
    /// </summary>
    /// <param name="cancellation">The reason.</param>
    /// <returns>The description.</returns>
    public static string OrderCancellation(OrderCancellation cancellation) => cancellation switch
    {
        Domain.Orders.OrderCancellation.CustomerCancelled => "Zrušeno před přijetím",
        Domain.Orders.OrderCancellation.PlayerDeclined => "Odmítnuto",
        Domain.Orders.OrderCancellation.AcceptTimeout => "Nepřijato včas",
        Domain.Orders.OrderCancellation.AdminRefunded => "Vráceno po kontrole problému",
        Domain.Orders.OrderCancellation.AccountDeleted => "Zrušeno, protože druhá strana smazala účet",
        _ => cancellation.ToString(),
    };

    /// <summary>
    ///     Formats a number of reviews with the correct Czech plural: 1 recenze, 3 recenze, 5 recenzí.
    /// </summary>
    /// <param name="count">How many reviews.</param>
    /// <returns>For example „12 recenzí“.</returns>
    public static string Reviews(int count)
    {
        return $"{count:N0} {(count is >= 1 and <= 4 ? "recenze" : "recenzí")}";
    }

    /// <summary>
    ///     Formats a number of orders, for example on a player's card.
    /// </summary>
    /// <param name="count">How many orders.</param>
    /// <returns>For example „1 objednávka“, „3 objednávky“ or „12 objednávek“.</returns>
    public static string Orders(int count)
    {
        return $"{count:N0} {count switch { 1 => "objednávka", >= 2 and <= 4 => "objednávky", _ => "objednávek" }}";
    }

    /// <summary>
    ///     Formats a number of recommendations; „doporučení“ has the same form for every count.
    /// </summary>
    /// <param name="count">How many recommendations.</param>
    /// <returns>For example „12 doporučení“.</returns>
    public static string Recommendations(int count) => $"{count:N0} doporučení";

    /// <summary>
    ///     Formats an average rating with one decimal, the Czech way: „4,5“.
    /// </summary>
    /// <param name="average">The average number of stars.</param>
    /// <returns>The formatted rating.</returns>
    public static string Rating(double average)
    {
        return average.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("cs-CZ"));
    }

    /// <summary>
    ///     Converts a time to Czech local time (Europe/Prague), independent of the server's time zone.
    /// </summary>
    /// <param name="value">The time.</param>
    /// <returns>The same instant in Prague time (or UTC if the time zone database is missing).</returns>
    public static DateTimeOffset InPragueTime(DateTimeOffset value)
    {
        return PragueTimeZone is null ? value.ToUniversalTime() : TimeZoneInfo.ConvertTime(value, PragueTimeZone);
    }

    /// <summary>
    ///     Gets how a player plays: "Kompetitivně", "Pro zábavu" or "Kompetitivně i pro zábavu".
    /// </summary>
    /// <param name="playStyles">The play styles.</param>
    /// <returns>The label, or <see langword="null" /> for <see cref="PlayStyles.None" />.</returns>
    public static string? PlayStyle(PlayStyles playStyles)
    {
        return playStyles switch
        {
            PlayStyles.Competitive => "Kompetitivně",
            PlayStyles.Casual => "Pro zábavu",
            PlayStyles.Both => "Kompetitivně i pro zábavu",
            _ => null,
        };
    }

    /// <summary>
    ///     Gets a one-line summary of a service's game, e.g. "Valorant · Gold · Kompetitivně".
    /// </summary>
    /// <param name="gameKey">The game key.</param>
    /// <param name="rankKey">The rank key.</param>
    /// <param name="playStyles">The play styles.</param>
    /// <returns>The summary, or <see langword="null" /> when the service is not tied to a known game.</returns>
    public static string? ServiceGame(string? gameKey, string? rankKey, PlayStyles playStyles)
    {
        if (GameCatalog.Find(gameKey) is not { } game)
        {
            return null;
        }

        List<string> parts = [game.Name];
        if (game.FindRank(rankKey) is { } rank)
        {
            parts.Add(rank.Name);
        }

        if (PlayStyle(playStyles) is { } style)
        {
            parts.Add(style);
        }

        return string.Join(" · ", parts);
    }

    /// <summary>
    ///     Gets the heading of a gender group on the Hráči and Služby pages: "Hráčky", "Hráči" or "Ostatní".
    /// </summary>
    /// <param name="group">The gender group.</param>
    /// <returns>The heading.</returns>
    public static string GenderGroupHeading(GenderGroup group)
    {
        return group switch
        {
            GenderGroup.Women => "Hráčky",
            GenderGroup.Men => "Hráči",
            _ => "Ostatní",
        };
    }
}
