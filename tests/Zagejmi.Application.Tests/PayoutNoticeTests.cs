using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Tests;

public sealed class PayoutNoticeTests
{
    private readonly TestWorld world = new();
    private readonly PickySender sender = new();
    private readonly User playerUser;
    private readonly PlayerProfile player;
    private string[] adminEmails = ["admin@example.test", "druhy@example.test"];

    public PayoutNoticeTests()
    {
        (this.playerUser, _) = this.world.AddUser("eva", verified: true);
        this.world.AddUser("admin", verified: true);
        this.world.AddUser("druhy", verified: true);
        this.player = new PlayerProfile(Guid.CreateVersion7(), this.playerUser.Id, "Eva <b>Pro</b>");
        this.world.Profiles.Players.Add(this.player);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_admin_learns_about_a_new_request_once()
    {
        this.Add(PayoutStatus.Requested);

        await this.NotifyAsync();
        await this.NotifyAsync();

        Assert.Equal(["admin@example.test", "druhy@example.test"], this.sender.Sent.Select(m => m.To).Order());
        (_, string subject, string body) = this.sender.Sent[0];
        Assert.Equal("Nová žádost o výplatu", subject);
        Assert.Contains("Eva &lt;b&gt;Pro&lt;/b&gt;", body, StringComparison.Ordinal);
        Assert.Contains("600", body, StringComparison.Ordinal);
        Assert.Contains("https://zagejmi.example.test/admin/payouts", body, StringComparison.Ordinal);
        this.AssertNoAccount();
    }

    [Fact]
    public async Task Player_learns_that_the_money_was_sent()
    {
        this.Add(PayoutStatus.Paid);

        await this.NotifyAsync();
        await this.NotifyAsync();

        (string to, string subject, string body) = Assert.Single(this.sender.Sent);
        Assert.Equal(("eva@example.test", "Výplata odeslána"), (to, subject));
        Assert.Contains("https://zagejmi.example.test/wallet", body, StringComparison.Ordinal);
        this.AssertNoAccount();
    }

    [Fact]
    public async Task Player_learns_why_the_payout_was_rejected()
    {
        this.Add(PayoutStatus.Rejected, "Účet <neexistuje>.");

        await this.NotifyAsync();

        (string to, string subject, string body) = Assert.Single(this.sender.Sent);
        Assert.Equal(("eva@example.test", "Výplata zamítnuta"), (to, subject));
        Assert.Contains("&lt;neexistuje&gt;", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PayoutStatus.Sending)]
    [InlineData(PayoutStatus.Cancelled)]
    public async Task Other_changes_send_nothing(PayoutStatus status)
    {
        this.Add(status);

        await this.NotifyAsync();

        Assert.Empty(this.sender.Sent);
    }

    [Fact]
    public async Task Failing_address_is_tried_again_and_does_not_stop_the_others()
    {
        Payout paid = this.Add(PayoutStatus.Paid);
        this.world.Clock.Advance(TimeSpan.FromMinutes(1));
        this.Add(PayoutStatus.Requested);
        this.sender.Failing.Add("eva@example.test");

        await this.NotifyAsync();
        Assert.Equal(2, this.sender.Sent.Count);
        Assert.Null(this.world.Payouts.Stored[paid.Id].NotifiedStatus);

        this.sender.Failing.Clear();
        this.world.Clock.Advance(TimeSpan.FromMinutes(1));
        await this.NotifyAsync();
        Assert.Equal("eva@example.test", this.sender.Sent[2].To);
        Assert.Equal(3, this.sender.Sent.Count);
    }

    [Fact]
    public async Task One_failing_admin_does_not_repeat_the_email_to_the_other()
    {
        this.Add(PayoutStatus.Requested);
        this.sender.Failing.Add("admin@example.test");

        await this.NotifyAsync();
        await this.NotifyAsync();

        Assert.Equal("druhy@example.test", Assert.Single(this.sender.Sent).To);
    }

    [Fact]
    public async Task Address_that_keeps_failing_is_tried_less_and_less_often_and_then_given_up()
    {
        Payout paid = this.Add(PayoutStatus.Paid);
        this.sender.Failing.Add("eva@example.test");

        await this.NotifyAsync();
        foreach (int minutes in new[] { 1, 5, 30, 120, 480, 1440 })
        {
            int before = this.sender.Attempts;
            this.world.Clock.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
            await this.NotifyAsync();
            Assert.Equal(before, this.sender.Attempts);
            Assert.Null(this.world.Payouts.Stored[paid.Id].NotifiedStatus);

            this.world.Clock.Advance(TimeSpan.FromSeconds(1));
            await this.NotifyAsync();
            Assert.Equal(before + 1, this.sender.Attempts);
        }

        Assert.Equal(PayoutStatus.Paid, this.world.Payouts.Stored[paid.Id].NotifiedStatus);
    }

    [Fact]
    public async Task New_status_does_not_wait_for_the_failed_email_about_the_old_one()
    {
        Payout requested = this.Add(PayoutStatus.Requested);
        this.sender.Failing.Add("admin@example.test");
        this.sender.Failing.Add("druhy@example.test");
        await this.NotifyAsync();

        Payout failed = this.world.Payouts.Stored[requested.Id];
        Assert.Equal(1, failed.NotifyFailures);
        Guid admin = Guid.CreateVersion7();
        this.world.Payouts.Stored[requested.Id] = failed.StartSending(admin).MarkPaid(admin, this.world.Clock.GetUtcNow());
        await this.NotifyAsync();

        Assert.Equal("Výplata odeslána", Assert.Single(this.sender.Sent).Subject);
        Assert.Equal(0, this.world.Payouts.Stored[requested.Id].NotifyFailures);
    }

    [Fact]
    public async Task Nobody_to_tell_is_not_tried_again()
    {
        this.adminEmails = [];
        Payout requested = this.Add(PayoutStatus.Requested);
        this.world.Users.Items.Remove(this.playerUser);
        Payout paid = this.Add(PayoutStatus.Paid);

        await this.NotifyAsync();

        Assert.Empty(this.sender.Sent);
        Assert.Equal(PayoutStatus.Requested, this.world.Payouts.Stored[requested.Id].NotifiedStatus);
        Assert.Equal(PayoutStatus.Paid, this.world.Payouts.Stored[paid.Id].NotifiedStatus);
    }

    private Payout Add(PayoutStatus status, string? reason = null)
    {
        DateTimeOffset now = this.world.Clock.GetUtcNow();
        Payout payout = new()
        {
            Id = Guid.CreateVersion7(),
            PlayerProfileId = this.player.Id,
            Goins = 600,
            FromBonus = 0,
            CreatedAt = now,
            ProtectedAccount = "encrypted",
            AccountEnding = "5399",
            Status = status,
            RejectReason = reason,
            ClosedAt = status is PayoutStatus.Requested or PayoutStatus.Sending ? null : now,
        };
        this.world.Payouts.Stored.Add(payout.Id, payout);
        return payout;
    }

    private Task NotifyAsync() => new NotifyPayoutsHandler(
        this.world.Payouts,
        this.world.Users,
        this.world.Profiles,
        this.sender,
        new FakeSiteLinks(),
        this.world.Clock,
        Options.Create(new AdminOptions { Emails = this.adminEmails }),
        NullLogger<NotifyPayoutsHandler>.Instance).Handle(Ct);

    private void AssertNoAccount() => Assert.All(this.sender.Sent, m =>
    {
        Assert.DoesNotContain("5399", m.Subject + m.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("encrypted", m.Subject + m.Body, StringComparison.Ordinal);
    });

    private sealed class PickySender : IEmailSender
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = [];

        public HashSet<string> Failing { get; } = [];

        public int Attempts { get; private set; }

        public Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
        {
            this.Attempts++;
            if (this.Failing.Contains(toEmail))
            {
                throw new InvalidOperationException("Refused.");
            }

            this.Sent.Add((toEmail, subject, htmlBody));
            return Task.CompletedTask;
        }
    }
}
