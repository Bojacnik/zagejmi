using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Orders;

namespace Zagejmi.Application.Orders.Notices;

/// <summary>
///     Sends the stored order emails that are due. Runs periodically. An email is marked as sent only after the mail
///     server took it, so a crash in between can send it twice but never lose it.
/// </summary>
public sealed partial class DeliverOrderNoticesHandler
{
    private const int BatchSize = 50;

    // About a day and a half in total, so an outage over a night does not lose anything.
    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(8),
        TimeSpan.FromHours(24),
    ];

    private readonly IOrderNoticeRepository noticeRepository;
    private readonly IOrderRepository orderRepository;
    private readonly IOrderMessageRepository messageRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IUserRepository userRepository;
    private readonly IEmailSender emailSender;
    private readonly ISiteLinks links;
    private readonly TimeProvider clock;
    private readonly AdminOptions admins;
    private readonly ILogger<DeliverOrderNoticesHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DeliverOrderNoticesHandler" /> class.
    /// </summary>
    /// <param name="noticeRepository">The stored emails.</param>
    /// <param name="orderRepository">The order repository.</param>
    /// <param name="messageRepository">The message repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="emailSender">Sends the emails.</param>
    /// <param name="links">Builds links to the site.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="admins">Who the admins are.</param>
    /// <param name="logger">The logger.</param>
    public DeliverOrderNoticesHandler(
        IOrderNoticeRepository noticeRepository,
        IOrderRepository orderRepository,
        IOrderMessageRepository messageRepository,
        IProfileRepository profileRepository,
        IUserRepository userRepository,
        IEmailSender emailSender,
        ISiteLinks links,
        TimeProvider clock,
        IOptions<AdminOptions> admins,
        ILogger<DeliverOrderNoticesHandler> logger)
    {
        this.noticeRepository = noticeRepository;
        this.orderRepository = orderRepository;
        this.messageRepository = messageRepository;
        this.profileRepository = profileRepository;
        this.userRepository = userRepository;
        this.emailSender = emailSender;
        this.links = links;
        this.clock = clock;
        this.admins = admins.Value;
        this.logger = logger;
    }

    /// <summary>
    ///     Sends what is due. Stops at the first failure: the mail server is probably down, and the next run continues
    ///     with the other emails because the failed one waits longer.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>How many stored emails were sent.</returns>
    public async Task<int> Handle(CancellationToken cancellationToken = default)
    {
        int sent = 0;
        foreach (DueOrderNotice notice in await this.noticeRepository.GetDueAsync(
                     this.clock.GetUtcNow(), BatchSize, cancellationToken))
        {
            OrderNoticeResult result;
            try
            {
                result = await this.SendAsync(notice, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                await this.PlanRetryAsync(notice, ex, cancellationToken);
                return sent;
            }

            // Not cancellable: the email is out, so stopping the application now must not make it go out again.
            await this.noticeRepository.CompleteAsync(notice.Id, result, this.clock.GetUtcNow(), CancellationToken.None);
            sent += result == OrderNoticeResult.Sent ? 1 : 0;
        }

        return sent;
    }

    private async Task<OrderNoticeResult> SendAsync(DueOrderNotice notice, CancellationToken cancellationToken)
    {
        Order? order = await this.orderRepository.GetAsync(notice.OrderId, cancellationToken);
        if (order is null || !OrderNotices.IsCurrent(notice.Kind, order))
        {
            return OrderNoticeResult.Skipped;
        }

        if (notice.Kind == OrderNoticeKind.Message
            && !await this.messageRepository.HasUnreadAsync(
                order.Id,
                notice.Recipient == OrderNoticeRecipient.Customer ? OrderRole.Customer : OrderRole.Player,
                cancellationToken))
        {
            return OrderNoticeResult.Skipped;
        }

        IReadOnlyList<string> addresses = await this.AddressesAsync(notice.Recipient, order, cancellationToken);
        if (addresses.Count == 0)
        {
            if (notice.Recipient == OrderNoticeRecipient.Admin)
            {
                this.LogNoAdmin(order.Id);
            }

            return OrderNoticeResult.Skipped;
        }

        IReadOnlyDictionary<Guid, ProfileCard> cards = await this.profileRepository.GetProfileCardsAsync(
            [order.CustomerProfileId, order.PlayerProfileId],
            cancellationToken);
        OrderNoticeEmail email = OrderNoticeEmail.Create(
            notice.Kind,
            notice.Recipient,
            order,
            NameOf(order.CustomerProfileId),
            NameOf(order.PlayerProfileId),
            this.links.To(notice.Recipient switch
            {
                OrderNoticeRecipient.Customer => "/orders",
                OrderNoticeRecipient.Player => "/orders/incoming",
                _ => "/admin/orders",
            }));

        foreach (string address in addresses)
        {
            await this.emailSender.SendEmailAsync(address, email.Subject, email.Html, cancellationToken);
        }

        return OrderNoticeResult.Sent;

        string NameOf(Guid profileId) =>
            (cards.TryGetValue(profileId, out ProfileCard? card) ? card : ProfileCard.Deleted(profileId)).DisplayName;
    }

    private async Task<IReadOnlyList<string>> AddressesAsync(
        OrderNoticeRecipient recipient,
        Order order,
        CancellationToken cancellationToken)
    {
        if (recipient == OrderNoticeRecipient.Admin)
        {
            List<string> addresses = [];
            foreach (string email in this.admins.Emails.Select(e => e.Trim()).Where(e => e.Length > 0))
            {
                if (await this.userRepository.GetByUserNameOrEmailAsync(email, cancellationToken) is { } admin
                    && this.admins.IsAdmin(admin))
                {
                    addresses.Add(admin.AuthCredentials.Email);
                }
            }

            return addresses;
        }

        Guid profileId = recipient == OrderNoticeRecipient.Customer ? order.CustomerProfileId : order.PlayerProfileId;
        Guid? userId = await this.profileRepository.GetOwnerUserIdAsync(profileId, cancellationToken);
        User? user = userId is { } id ? await this.userRepository.GetByIdAsync(id, cancellationToken) : null;
        return user is null ? [] : [user.AuthCredentials.Email];
    }

    private async Task PlanRetryAsync(DueOrderNotice notice, Exception exception, CancellationToken cancellationToken)
    {
        DateTimeOffset now = this.clock.GetUtcNow();
        if (notice.Attempts < RetryDelays.Length)
        {
            this.LogRetry(exception, notice.Kind, notice.OrderId);
            await this.noticeRepository.RetryAsync(notice.Id, now + RetryDelays[notice.Attempts], cancellationToken);
        }
        else
        {
            this.LogGaveUp(exception, notice.Kind, notice.OrderId);
            await this.noticeRepository.CompleteAsync(notice.Id, OrderNoticeResult.Failed, now, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending the {Kind} email of order {OrderId} failed, it will be tried again.")]
    private partial void LogRetry(Exception exception, OrderNoticeKind kind, Guid orderId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Gave up sending the {Kind} email of order {OrderId}.")]
    private partial void LogGaveUp(Exception exception, OrderNoticeKind kind, Guid orderId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Order {OrderId} was reported, but there is no verified admin (Admin:Emails) to tell.")]
    private partial void LogNoAdmin(Guid orderId);
}
