using System;
using System.Linq;
using System.Net;

using Zagejmi.Domain.Orders;

namespace Zagejmi.Application.Orders.Notices;

/// <summary>
///     The subject and HTML of an order email. It names the other side only by the display name and leaves out what they
///     wrote (e.g. a problem description): that stays on the site.
/// </summary>
/// <param name="Subject">The subject.</param>
/// <param name="Html">The body.</param>
public sealed record OrderNoticeEmail(string Subject, string Html)
{
    /// <summary>
    ///     Writes the email.
    /// </summary>
    /// <param name="kind">What it is about.</param>
    /// <param name="recipient">Who gets it.</param>
    /// <param name="order">The order as it is now.</param>
    /// <param name="customerName">The customer's display name.</param>
    /// <param name="playerName">The player's display name.</param>
    /// <param name="link">The page with the order.</param>
    /// <returns>The email.</returns>
    public static OrderNoticeEmail Create(
        OrderNoticeKind kind,
        OrderNoticeRecipient recipient,
        Order order,
        string customerName,
        string playerName,
        string link)
    {
        ArgumentNullException.ThrowIfNull(order);
        (string title, string[] lines) = Text(kind, recipient, order, customerName, playerName);
        string greeting = recipient switch
        {
            OrderNoticeRecipient.Customer => $"Ahoj {customerName},",
            OrderNoticeRecipient.Player => $"Ahoj {playerName},",
            _ => "Ahoj,",
        };
        string paragraphs = string.Concat(lines.Where(l => l.Length > 0).Select(l => $"<p>{Encode(l)}</p>\n"));
        string html =
            $"""
             <p>{Encode(greeting)}</p>
             {paragraphs}<p><strong>{Encode(order.ServiceName)}</strong><br>{order.Quantity} × {Encode(CzechText.Goins(order.UnitPrice))} {Encode(order.PriceUnit ?? string.Empty)}, celkem {Encode(CzechText.Goins(order.Total))}</p>
             <p><a href="{Encode(link)}" style="display:inline-block;padding:10px 18px;border-radius:8px;background:#7c3aed;color:#ffffff;text-decoration:none;font-weight:bold">Otevřít objednávky</a></p>
             <p style="color:#666666;font-size:13px">Tento e-mail ti posíláme, protože se týká objednávky na Zagejmi. Neodpovídej na něj.</p>
             """;
        string service = new([.. order.ServiceName.Select(c => char.IsControl(c) ? ' ' : c)]);
        return new OrderNoticeEmail($"{title}: {service}", html);
    }

    private static (string Title, string[] Lines) Text(
        OrderNoticeKind kind,
        OrderNoticeRecipient recipient,
        Order order,
        string customer,
        string player)
    {
        string earning = order.IsBonusOnly
            ? "Zákazník platí jen bonusovými Goiny, za tuto objednávku nedostaneš výplatu."
            : order.Total > 0 ? $"Po dokončení dostaneš {CzechText.Goins(order.PlayerShare)}." : string.Empty;
        string refund = order.Total > 0
            ? $"Do peněženky se ti vrátilo {CzechText.Goins(order.Total)}."
            : string.Empty;

        return kind switch
        {
            OrderNoticeKind.Placed => (
                "Nová objednávka",
                [
                    $"máš novou objednávku od {customer}.",
                    $"Přijmi ji nebo odmítni do {CzechText.When(order.AcceptDeadline)}, jinak se sama zruší.",
                    earning,
                ]),
            OrderNoticeKind.AcceptReminder => (
                "Objednávka brzy propadne",
                [
                    $"objednávka od {customer} pořád čeká na tvoji odpověď.",
                    $"Přijmi ji nebo odmítni do {CzechText.When(order.AcceptDeadline)}, jinak se sama zruší.",
                ]),
            OrderNoticeKind.Accepted => (
                "Objednávka přijata",
                [$"{player} tvoji objednávku přijímá. Můžete hrát!"]),
            OrderNoticeKind.Finished => (
                "Potvrď, že je odehráno",
                [
                    order.Outcome == OrderOutcome.CustomerNoShow
                        ? $"{player} uvádí, že se hra neuskutečnila kvůli tvojí neúčasti."
                        : $"{player} uvádí, že je odehráno.",
                    $"Potvrď to, nebo nahlas problém do {CzechText.When(order.ConfirmDeadline!.Value)}. Potom se objednávka uzavře sama.",
                ]),
            OrderNoticeKind.Completed => (
                "Objednávka dokončena",
                [
                    $"objednávka od {customer} je dokončená.",
                    order.IsBonusOnly
                        ? "Byla zaplacená jen bonusovými Goiny, takže k ní výplata není."
                        : order.Total > 0 ? $"Do peněženky ti přibylo {CzechText.Goins(order.PlayerShare)}." : string.Empty,
                ]),
            OrderNoticeKind.Reported when recipient == OrderNoticeRecipient.Admin => (
                "Nahlášená objednávka",
                [
                    $"u objednávky mezi {customer} (zákazník) a {player} (hráč) je nahlášený problém.",
                    "Goiny jsou pozastavené, dokud nerozhodneš.",
                ]),
            OrderNoticeKind.Reported => (
                "Nahlášený problém",
                [
                    $"u objednávky od {customer} je nahlášený problém. Popis najdeš u objednávky.",
                    "Goiny jsou pozastavené, dokud nerozhodne administrátor.",
                ]),
            OrderNoticeKind.Resolved => (
                "Rozhodnutí o objednávce",
                [Resolution(recipient, order), recipient == OrderNoticeRecipient.Customer && order.Status == OrderStatus.Cancelled ? refund : string.Empty]),
            OrderNoticeKind.Cancelled => (
                "Objednávka zrušena",
                [
                    order.Cancellation switch
                    {
                        OrderCancellation.CustomerCancelled => $"{customer} ruší svoji objednávku. Nemusíš nic dělat.",
                        OrderCancellation.PlayerDeclined => $"{player} tvoji objednávku nemůže přijmout.",
                        OrderCancellation.AcceptTimeout => $"od {player} nepřišla včas odpověď, takže se objednávka zrušila.",
                        _ => "objednávka se zrušila, protože účet druhé strany už neexistuje.",
                    },
                    recipient == OrderNoticeRecipient.Customer ? refund : string.Empty,
                ]),
            OrderNoticeKind.Message => (
                "Nový vzkaz",
                [
                    $"u objednávky máš nový vzkaz od {(recipient == OrderNoticeRecipient.Customer ? player : customer)}.",
                    "Přečteš si ho u objednávky.",
                ]),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown order notice."),
        };
    }

    private static string Resolution(OrderNoticeRecipient recipient, Order order)
    {
        bool forCustomer = order.Status == OrderStatus.Cancelled;
        if (recipient == OrderNoticeRecipient.Customer)
        {
            return forCustomer
                ? "administrátor rozhodl nahlášený problém ve tvůj prospěch."
                : "administrátor rozhodl nahlášený problém ve prospěch hráče. Objednávka je dokončená.";
        }

        if (forCustomer)
        {
            return "administrátor rozhodl nahlášený problém ve prospěch zákazníka a objednávku zrušil.";
        }

        return order.PlayerShare > 0
            ? $"administrátor rozhodl nahlášený problém ve tvůj prospěch. Do peněženky ti přibylo {CzechText.Goins(order.PlayerShare)}."
            : "administrátor rozhodl nahlášený problém ve tvůj prospěch. Objednávka je dokončená.";
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
