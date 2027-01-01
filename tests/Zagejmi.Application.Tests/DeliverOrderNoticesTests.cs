using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Orders.Messages;
using Zagejmi.Application.Orders.Notices;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Orders;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Profiles.Players;

namespace Zagejmi.Application.Tests;

public sealed class DeliverOrderNoticesTests
{
    private readonly TestWorld world = new();
    private readonly User playerUser;
    private readonly CustomerProfile customer;
    private readonly PlayerProfile player;
    private string[] adminEmails = ["admin@example.test"];

    public DeliverOrderNoticesTests()
    {
        (_, this.customer) = this.world.AddUser("jana", verified: true);
        (this.playerUser, _) = this.world.AddUser("eva", verified: true);
        this.world.AddUser("admin", verified: true);
        this.player = new PlayerProfile(Guid.CreateVersion7(), this.playerUser.Id, "Eva <b>Pro</b>");
        this.world.Profiles.Players.Add(this.player);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Player_gets_the_new_order_once_with_encoded_names_and_no_address_of_the_customer()
    {
        await this.PlaceAsync(serviceName: "Duo <script>");

        Assert.Equal(1, await this.DeliverAsync());
        Assert.Equal(0, await this.DeliverAsync());

        (string to, string subject, string body) = Assert.Single(this.world.Email.Sent);
        Assert.Equal("eva@example.test", to);
        Assert.Equal("Nová objednávka: Duo <script>", subject);
        Assert.Contains("Eva &lt;b&gt;Pro&lt;/b&gt;", body);
        Assert.Contains("Duo &lt;script&gt;", body);
        Assert.Contains("od jana", body);
        Assert.Contains("https://zagejmi.test/orders/incoming", body);
        Assert.Contains("15. 11. 2026 13:00", body); // 48 hours later, in Prague time
        Assert.Contains("90 Goin", body);
        Assert.DoesNotContain("jana@example.test", body);
    }

    [Fact]
    public async Task Bonus_only_order_says_there_is_no_payout()
    {
        await this.PlaceAsync(bonusOnly: true);
        await this.DeliverAsync();

        Assert.Contains("nedostaneš výplatu", WebUtility.HtmlDecode(Assert.Single(this.world.Email.Sent).Body));
    }

    [Fact]
    public async Task Reminder_is_sent_only_while_the_order_still_waits()
    {
        await this.PlaceAsync();
        Order accepted = await this.PlaceAsync();
        await this.DeliverAsync();
        await this.ChangeAsync(accepted, o => o.Accept(this.Now));
        await this.DeliverAsync();
        this.world.Email.Sent.Clear();

        this.world.Clock.Advance(TimeSpan.FromHours(36));
        Assert.Equal(1, await this.DeliverAsync());

        Assert.StartsWith("Objednávka brzy propadne", Assert.Single(this.world.Email.Sent).Subject);
        Assert.Contains(this.world.Orders.Notices, n => n.OrderId == accepted.Id && n.Result == OrderNoticeResult.Skipped);
    }

    [Fact]
    public async Task Failed_email_is_tried_again_later_and_does_not_hold_back_the_others()
    {
        await this.PlaceAsync();
        this.world.Email.Fail = true;
        Assert.Equal(0, await this.DeliverAsync());

        this.world.Email.Fail = false;
        await this.PlaceAsync();
        Assert.Equal(1, await this.DeliverAsync()); // the second one; the first waits a minute
        this.world.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, await this.DeliverAsync());
    }

    [Fact]
    public async Task Email_is_given_up_after_the_last_attempt()
    {
        Order order = await this.PlaceAsync();
        await this.ChangeAsync(order, o => o.Accept(this.Now)); // never becomes outdated
        this.world.Email.Fail = true;

        for (int i = 0; i < 8; i++)
        {
            await this.DeliverAsync();
            this.world.Clock.Advance(TimeSpan.FromHours(24));
        }

        FakeOrderRepository.StoredNotice notice = this.world.Orders.Notices.Single(n => n.Kind == OrderNoticeKind.Accepted);
        Assert.Equal(OrderNoticeResult.Failed, notice.Result);
        Assert.Equal(6, notice.Attempts);
    }

    [Fact]
    public async Task Report_reaches_the_player_and_the_admin_without_the_description()
    {
        await this.ReportAsync();
        await this.DeliverAsync();

        Assert.Equal(
            ["admin@example.test", "eva@example.test"],
            this.world.Email.Sent.Where(e => e.Subject.StartsWith("Nahláš", StringComparison.Ordinal)).Select(e => e.To).Order());
        Assert.All(this.world.Email.Sent, e => Assert.DoesNotContain("Tajný popis", e.Body));
        Assert.Contains(this.world.Email.Sent, e => e.Body.Contains("/admin/orders", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Report_without_an_admin_is_skipped()
    {
        this.adminEmails = [string.Empty];
        await this.ReportAsync();
        await this.DeliverAsync();

        Assert.Equal(
            OrderNoticeResult.Skipped,
            this.world.Orders.Notices.Single(n => n.Recipient == OrderNoticeRecipient.Admin).Result);
    }

    [Fact]
    public async Task Only_the_remaining_side_hears_about_a_deleted_account()
    {
        Order order = await this.PlaceAsync();
        await this.ChangeAsync(order, o => o.CancelForDeletedAccount(this.Now));
        await this.world.Users.RemoveAsync(this.playerUser.Id, Ct);
        this.world.Clock.Advance(TimeSpan.FromMinutes(5));
        await this.DeliverAsync();

        (string to, _, string body) = Assert.Single(this.world.Email.Sent);
        Assert.Equal("jana@example.test", to);
        string text = WebUtility.HtmlDecode(body);
        Assert.Contains("účet druhé strany už neexistuje", text);
        Assert.Contains("vrátilo 100 Goinů", text);
    }

    [Fact]
    public async Task New_message_is_emailed_without_its_text_unless_it_was_read_in_time()
    {
        Order order = await this.PlaceAsync();
        await this.DeliverAsync();
        this.world.Email.Sent.Clear();

        await this.world.Orders.AddAsync(new OrderMessage(Guid.CreateVersion7(), order.Id, OrderRole.Player, "Tajný Discord", this.Now), Ct);
        Assert.Equal(0, await this.DeliverAsync()); // waits a minute, the customer may be looking at it
        this.world.Clock.Advance(OrderNotices.MessageDelay);
        Assert.Equal(1, await this.DeliverAsync());
        (string to, string subject, string body) = Assert.Single(this.world.Email.Sent);
        Assert.Equal("jana@example.test", to);
        Assert.StartsWith("Nový vzkaz", subject);
        Assert.DoesNotContain("Tajný", WebUtility.HtmlDecode(body));

        OrderMessage reply = new(Guid.CreateVersion7(), order.Id, OrderRole.Customer, "Jasně", this.Now);
        await this.world.Orders.AddAsync(reply, Ct);
        await this.world.Orders.MarkReadAsync([reply.Id], OrderRole.Player, this.player.Id, this.Now, Ct);
        this.world.Clock.Advance(OrderNotices.MessageDelay);
        Assert.Equal(0, await this.DeliverAsync());
    }

    private DateTimeOffset Now => this.world.Clock.GetUtcNow();

    private async Task ReportAsync()
    {
        Order order = await this.PlaceAsync();
        await this.ChangeAsync(order, o => o.Accept(this.Now));
        await this.ChangeAsync(order, o => o.Report("Tajný popis", this.Now));
    }

    private async Task<Order> PlaceAsync(string serviceName = "Valorant duo", bool bonusOnly = false)
    {
        Order order = Order.Place(
            this.customer.Id, this.player.Id, Guid.CreateVersion7(), serviceName, "/ hodina", 100, 1, 10, this.Now, TimeSpan.FromHours(48), bonusOnly);
        await this.world.Orders.PlaceAsync(order, null, null, Ct);
        return order;
    }

    private async Task ChangeAsync(Order order, Func<Order, Order.MoneyMove> change)
    {
        OrderStatus previous = order.Status;
        change(order);
        Assert.Equal(OrderWriteOutcome.Saved, await this.world.Orders.SaveTransitionAsync(order, previous, null, null, Ct));
    }

    private Task<int> DeliverAsync() => new DeliverOrderNoticesHandler(
        this.world.Orders,
        this.world.Orders,
        this.world.Orders,
        this.world.Profiles,
        this.world.Users,
        this.world.Email,
        new Links(),
        this.world.Clock,
        Options.Create(new AdminOptions { Emails = this.adminEmails }),
        NullLogger<DeliverOrderNoticesHandler>.Instance).Handle(Ct);

    private sealed class Links : ISiteLinks
    {
        public string To(string path) => $"https://zagejmi.test{path}";
    }
}
