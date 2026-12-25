using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Wallets.TopUps;

/// <summary>
///     The periodic work on top-ups: finishes payments whose message from the provider got lost, collects debts and tells
///     the admins about new ones.
/// </summary>
public sealed partial class ProcessTopUpsHandler
{
    private const int BatchSize = 20;

    private static readonly TimeSpan LookUpAfter = TimeSpan.FromMinutes(5);

    private readonly ITopUpRepository topUpRepository;
    private readonly SyncTopUpHandler sync;
    private readonly IPaymentGateway gateway;
    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IEmailSender emailSender;
    private readonly TimeProvider clock;
    private readonly AdminOptions admins;
    private readonly ILogger<ProcessTopUpsHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProcessTopUpsHandler" /> class.
    /// </summary>
    /// <param name="topUpRepository">The top-up repository.</param>
    /// <param name="sync">Looks payments up and settles debts.</param>
    /// <param name="gateway">The payment provider.</param>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="emailSender">Sends the emails.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="admins">Who the admins are.</param>
    /// <param name="logger">The logger.</param>
    public ProcessTopUpsHandler(
        ITopUpRepository topUpRepository,
        SyncTopUpHandler sync,
        IPaymentGateway gateway,
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IEmailSender emailSender,
        TimeProvider clock,
        IOptions<AdminOptions> admins,
        ILogger<ProcessTopUpsHandler> logger)
    {
        this.topUpRepository = topUpRepository;
        this.sync = sync;
        this.gateway = gateway;
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.emailSender = emailSender;
        this.clock = clock;
        this.admins = admins.Value;
        this.logger = logger;
    }

    /// <summary>
    ///     Does one round.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A task that completes when the round is done.</returns>
    public async Task Handle(CancellationToken cancellationToken = default)
    {
        if (this.gateway.IsAvailable)
        {
            await this.FinishPaymentsAsync(cancellationToken);
        }

        await this.sync.CollectDebtsAsync(null, cancellationToken);
        await this.ReportDebtsAsync(cancellationToken);
    }

    private async Task FinishPaymentsAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset before = this.clock.GetUtcNow() - LookUpAfter;
        foreach (TopUp topUp in await this.topUpRepository.GetUnfinishedAsync(before, BatchSize, cancellationToken))
        {
            try
            {
                await this.sync.Handle(topUp.Id, cancellationToken);
            }
            catch (PaymentGatewayException ex)
            {
                // Move it to the end of the queue, so one broken payment cannot hold up the others.
                this.LogLookupFailed(ex, topUp.Id);
                await this.topUpRepository.SaveAsync(topUp with { CheckedAt = this.clock.GetUtcNow() }, [], cancellationToken);
            }
        }
    }

    private async Task ReportDebtsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<string>? addresses = null;
        foreach (TopUp topUp in await this.topUpRepository.GetWithDebtAsync(null, cancellationToken))
        {
            if (topUp.Debt <= topUp.ReportedDebt)
            {
                continue;
            }

            addresses ??= await AdminContacts.GetAsync(this.admins, this.userRepository, cancellationToken);
            if (addresses.Count == 0)
            {
                this.LogNoAdmin(topUp.Id, topUp.Debt);
            }

            string html = await this.WriteEmailAsync(topUp, cancellationToken);
            foreach (string address in addresses)
            {
                await this.emailSender.SendEmailAsync(address, "Vrácená platba za Goiny", html, cancellationToken);
            }

            // Not cancellable: the email is out, so stopping the application now must not make it go out again.
            await this.topUpRepository.SaveAsync(topUp with { ReportedDebt = topUp.Debt }, [], CancellationToken.None);
        }
    }

    private async Task<string> WriteEmailAsync(TopUp topUp, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<Guid, ProfileCard> cards =
            await this.profileRepository.GetProfileCardsAsync([topUp.CustomerProfileId], cancellationToken);
        string customer = (cards.TryGetValue(topUp.CustomerProfileId, out ProfileCard? card)
            ? card
            : ProfileCard.Deleted(topUp.CustomerProfileId)).DisplayName;
        return
            $"""
             <p>Ahoj,</p>
             <p>platba za dobití peněženky se vrátila zákazníkovi, ale část Goinů už je utracená.</p>
             <p><strong>{WebUtility.HtmlEncode(customer)}</strong><br>dobití {CzechText.Goins(topUp.Goins)} ({CzechText.When(topUp.PaidAt ?? topUp.CreatedAt)}), chybí {CzechText.Goins(topUp.Debt)}</p>
             <p>Dokud dluh trvá, nejde z tohoto účtu vytvořit novou objednávku. Strhne se z dalších zaplacených Goinů. Platbu najdeš ve Stripu pod číslem {WebUtility.HtmlEncode(topUp.PaymentId)}.</p>
             """;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The payment of top-up {TopUpId} could not be looked up, it will be tried again.")]
    private partial void LogLookupFailed(Exception exception, Guid topUpId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Top-up {TopUpId} has a debt of {Debt} Goins, but there is no verified admin (Admin:Emails) to tell.")]
    private partial void LogNoAdmin(Guid topUpId, long debt);
}
