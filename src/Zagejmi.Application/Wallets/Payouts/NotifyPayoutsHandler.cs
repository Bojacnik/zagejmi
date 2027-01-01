using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Mail;
using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     Emails admins about new payout requests and players about sent and refused payouts. The emails never contain the
///     bank account.
/// </summary>
public sealed partial class NotifyPayoutsHandler
{
    private const int BatchSize = 50;

    private readonly IPayoutRepository payoutRepository;
    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IEmailSender emailSender;
    private readonly ISiteLinks links;
    private readonly TimeProvider clock;
    private readonly AdminOptions admins;
    private readonly ILogger<NotifyPayoutsHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="NotifyPayoutsHandler" /> class.
    /// </summary>
    /// <param name="payoutRepository">The payout repository.</param>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="emailSender">Sends the emails.</param>
    /// <param name="links">Creates links to the site.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="admins">Who the admins are.</param>
    /// <param name="logger">The logger.</param>
    public NotifyPayoutsHandler(
        IPayoutRepository payoutRepository,
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IEmailSender emailSender,
        ISiteLinks links,
        TimeProvider clock,
        IOptions<AdminOptions> admins,
        ILogger<NotifyPayoutsHandler> logger)
    {
        this.payoutRepository = payoutRepository;
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.emailSender = emailSender;
        this.links = links;
        this.clock = clock;
        this.admins = admins.Value;
        this.logger = logger;
    }

    /// <summary>
    ///     Sends the emails that are due.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the round is done.</returns>
    public async Task Handle(CancellationToken cancellationToken = default)
    {
        foreach (Payout payout in await this.payoutRepository.GetToNotifyAsync(this.clock.GetUtcNow(), BatchSize, cancellationToken))
        {
            Payout changed = payout with { NotifiedStatus = payout.Status };
            if (!await this.SendAsync(payout, cancellationToken))
            {
                if (EmailRetry.DelayAfter(payout.NotifyFailures) is { } delay)
                {
                    changed = payout with
                    {
                        NotifyFailures = payout.NotifyFailures + 1,
                        NotifyAfter = this.clock.GetUtcNow() + delay,
                    };
                }
                else
                {
                    this.LogGaveUp(payout.Id, payout.Status);
                }
            }

            // Not cancellable: the email is out, so stopping the application now must not make it go out again.
            await this.payoutRepository.SaveAsync(changed, null, CancellationToken.None);
        }
    }

    /// <summary>
    ///     Sends the email about one payout.
    /// </summary>
    /// <returns>Whether it is done: somebody got it, or there is nobody to write to.</returns>
    private async Task<bool> SendAsync(Payout payout, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> addresses = await this.AddressesAsync(payout, cancellationToken);
        if (addresses.Count == 0)
        {
            this.LogNobody(payout.Id, payout.Status);
            return true;
        }

        (string subject, string html) = await this.WriteAsync(payout, cancellationToken);
        bool sent = false;
        foreach (string address in addresses)
        {
            try
            {
                await this.emailSender.SendEmailAsync(address, subject, html, cancellationToken);
                sent = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                this.LogFailed(ex, payout.Id, payout.Status);
            }
        }

        return sent;
    }

    private async Task<IReadOnlyList<string>> AddressesAsync(Payout payout, CancellationToken cancellationToken)
    {
        if (payout.Status == PayoutStatus.Requested)
        {
            return await AdminContacts.GetAsync(this.admins, this.userRepository, cancellationToken);
        }

        Guid? userId = await this.profileRepository.GetOwnerUserIdAsync(payout.PlayerProfileId, cancellationToken);
        User? user = userId is { } id ? await this.userRepository.GetByIdAsync(id, cancellationToken) : null;
        return user is null ? [] : [user.AuthCredentials.Email];
    }

    private async Task<(string Subject, string Html)> WriteAsync(Payout payout, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<Guid, ProfileCard> cards =
            await this.profileRepository.GetProfileCardsAsync([payout.PlayerProfileId], cancellationToken);
        string player = WebUtility.HtmlEncode(
            (cards.GetValueOrDefault(payout.PlayerProfileId) ?? ProfileCard.Deleted(payout.PlayerProfileId)).DisplayName);
        string goins = CzechText.Goins(payout.Goins);
        (string subject, string greeting, string text, string page, string button) = payout.Status switch
        {
            PayoutStatus.Requested => (
                "Nová žádost o výplatu",
                "Ahoj,",
                $"<strong>{player}</strong> žádá o výplatu {goins} na účet.",
                "/admin/payouts",
                "Otevřít výplaty"),
            PayoutStatus.Paid => (
                "Výplata odeslána",
                $"Ahoj {player},",
                $"tvoje výplata {goins} je odeslaná na tvůj účet. Podle banky dorazí během jednoho až dvou pracovních dnů.",
                "/wallet",
                "Otevřít peněženku"),
            _ => (
                "Výplata zamítnuta",
                $"Ahoj {player},",
                $"výplatu {goins} jsme zamítli a Goiny ti vrátili do peněženky. Důvod: {WebUtility.HtmlEncode(payout.RejectReason)}",
                "/wallet",
                "Otevřít peněženku"),
        };
        string html =
            $"""
             <p>{greeting}</p>
             <p>{text}</p>
             <p><a href="{WebUtility.HtmlEncode(this.links.To(page))}" style="display:inline-block;padding:10px 18px;border-radius:8px;background:#7c3aed;color:#ffffff;text-decoration:none;font-weight:bold">{button}</a></p>
             <p style="color:#666666;font-size:13px">Tento e-mail ti posíláme, protože se týká výplaty na Zagejmi. Neodpovídej na něj.</p>
             """;
        return (subject, html);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Nobody to email about payout {PayoutId} ({Status}).")]
    private partial void LogNobody(Guid payoutId, PayoutStatus status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending the email about payout {PayoutId} ({Status}) failed.")]
    private partial void LogFailed(Exception exception, Guid payoutId, PayoutStatus status);

    [LoggerMessage(Level = LogLevel.Error, Message = "Gave up sending the email about payout {PayoutId} ({Status}).")]
    private partial void LogGaveUp(Guid payoutId, PayoutStatus status);
}
