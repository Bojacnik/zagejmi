using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Users.BanUser;
using Zagejmi.Application.Auth.Users.CreateUser;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Orders;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

/// <summary>
///     Banning an account: who may do it, what goes away and what stays.
/// </summary>
public sealed class AccountBanTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Banned_mailbox_cannot_register()
    {
        TestWorld world = new();
        world.AddUser("petr", verified: true);
        world.Bans.Mailboxes.Add("jana@gmail.com");

        ErrorDetail banned = (await Register(world, "nova", "ja.na+nova@gmail.com")).Error!;
        ErrorDetail taken = (await Register(world, "nova", "petr@example.test")).Error!;

        Assert.Equal(("User.AlreadyExists", taken.Message), (banned.Code, banned.Message));
        Assert.Single(world.Users.Items);
        Assert.Single(world.Profiles.Customers);
        Assert.Empty(world.Email.Sent);
    }

    [Fact]
    public async Task Only_an_admin_bans()
    {
        Setup s = new();
        User petr = s.World.AddUser("petr", verified: true).User;

        ErrorDetail error = (await s.Ban(admin: petr)).Error!;

        Assert.Equal(("Admin.Required", ErrorType.Forbidden), (error.Code, error.Type));
        s.AssertUntouched();
    }

    [Fact]
    public async Task Admin_cannot_ban_themselves_or_another_admin()
    {
        Setup s = new();
        User second = s.AddAdmin("druhy");

        Assert.Equal("Ban.Self", (await s.Ban(target: s.Admin)).Error?.Code);
        Assert.Equal("Ban.Admin", (await s.Ban(target: second)).Error?.Code);
        s.AssertUntouched();
    }

    [Theory]
    [InlineData(null, "Ban.ReasonRequired")]
    [InlineData("  ", "Ban.ReasonRequired")]
    [InlineData("long", "Ban.ReasonTooLong")]
    public async Task Reason_is_required(string? reason, string code)
    {
        Setup s = new();

        Assert.Equal(code, (await s.Ban(reason: reason == "long" ? new string('x', 501) : reason)).Error?.Code);
        s.AssertUntouched();
    }

    [Fact]
    public async Task Unknown_account_is_not_found()
    {
        Setup s = new();

        Assert.Equal(ErrorType.NotFound, (await s.Handler.Handle(new BanUserCommand(s.Admin.Id, Guid.CreateVersion7(), "Podvod"), Ct)).Error?.Type);
    }

    [Fact]
    public async Task Ban_removes_the_account_with_written_reviews()
    {
        Setup s = new();
        Order order = await s.PayOrderAsync(50);

        BanOutcome outcome = (await s.Ban(reason: " Podvod ")).Value;

        Assert.Equal(new BanOutcome(true, true), outcome);
        Assert.DoesNotContain(s.User, s.World.Users.Items);
        Assert.Equal([s.User.Id], s.World.ProfileEraser.Erased);
        Assert.Contains(s.User.Id, s.World.ProfileEraser.ReviewsDeleted);
        Assert.Equal(OrderStatus.Cancelled, s.World.Orders.Stored[order.Id].Status);
        Assert.Equal(50, await s.BalanceAsync(s.Customer.Id, AccountKind.CustomerPaid));
        Assert.Equal(new AccountBan(s.User.Id, s.Admin.Id, "Podvod", s.World.Clock.GetUtcNow(), true), s.World.Bans.Items[s.User.Id]);
        (string to, string subject, string body) = Assert.Single(s.World.Email.Sent);
        Assert.Equal(("jana@example.test", "Účet na Zagejmi je zablokovaný"), (to, subject));
        Assert.Contains("Podvod", body, StringComparison.Ordinal);
        Assert.Equal("User.AlreadyExists", (await Register(s.World, "nova", "jana+nova@example.test")).Error?.Code);
    }

    [Fact]
    public async Task Unverified_address_is_not_blocked()
    {
        Setup s = new();
        User unverified = s.World.AddUser("petr", verified: false).User;

        Assert.True((await s.Ban(target: unverified)).IsSuccess);

        Assert.Empty(s.World.Bans.Mailboxes);
    }

    [Fact]
    public async Task Goins_of_a_banned_account_stay()
    {
        Setup s = new();
        PlayerProfile player = s.AddPlayer();
        await s.BuyAsync(s.Customer.Id, 250);
        await s.EarnAsync(player.Id, 900);
        int posted = s.World.Wallets.Posted.Count;

        Assert.True((await s.Ban()).IsSuccess);

        Assert.Equal(250, await s.BalanceAsync(s.Customer.Id, AccountKind.CustomerPaid));
        Assert.Equal(900, await s.BalanceAsync(player.Id, AccountKind.PlayerEarnings));
        Assert.Equal(posted, s.World.Wallets.Posted.Count);
    }

    [Fact]
    public async Task Requested_payout_is_cancelled_and_a_started_one_blocks_the_ban()
    {
        Setup s = new();
        PlayerProfile player = s.AddPlayer();
        await s.EarnAsync(player.Id, 900);
        Payout payout = await s.RequestPayoutAsync(player.Id, 600);
        await s.World.Payouts.SaveAsync(payout.StartSending(s.Admin.Id), null, Ct);

        Assert.Equal("Ban.PayoutInProgress", (await s.Ban()).Error?.Code);
        s.AssertUntouched();

        Payout sending = (await s.World.Payouts.GetAsync(payout.Id, Ct))!;
        await s.World.Payouts.SaveAsync(sending with { Status = PayoutStatus.Requested }, null, Ct);
        Assert.True((await s.Ban()).IsSuccess);
        Assert.Equal(PayoutStatus.Cancelled, (await s.World.Payouts.GetAsync(payout.Id, Ct))!.Status);
        Assert.Equal(900, await s.BalanceAsync(player.Id, AccountKind.PlayerEarnings));
    }

    [Fact]
    public async Task Deleted_account_can_be_banned_later()
    {
        Setup s = new();
        s.World.Users.SignUpBonusClaims["jana@example.test"] = s.User.Id;
        s.World.Users.Items.Remove(s.User);

        BanOutcome outcome = (await s.Ban()).Value;

        Assert.Equal(new BanOutcome(true, null), outcome);
        Assert.Contains(s.User.Id, s.World.ProfileEraser.ReviewsDeleted);
        Assert.Equal(["jana@example.test"], s.World.Bans.Mailboxes);
        Assert.Empty(s.World.Email.Sent);
    }

    [Fact]
    public async Task Account_deleted_during_the_ban_is_banned_anyway()
    {
        Setup s = new();
        s.World.Bans.BeforeBan = () => s.World.Users.Items.Remove(s.User);

        Assert.True((await s.Ban()).IsSuccess);

        Assert.Contains(s.User.Id, s.World.ProfileEraser.ReviewsDeleted);
        Assert.Equal(["jana@example.test"], s.World.Bans.Mailboxes);
    }

    [Fact]
    public async Task Second_ban_is_refused()
    {
        Setup s = new();
        Assert.True((await s.Ban()).IsSuccess);

        Assert.Equal("Ban.AlreadyBanned", (await s.Ban()).Error?.Code);

        // Also when the other admin was faster only by a moment.
        User petr = s.World.AddUser("petr", verified: true).User;
        s.World.Bans.BeforeBan = () => s.World.Bans.Items[petr.Id] = new AccountBan(petr.Id, s.Admin.Id, "Dřív", default, true);
        Assert.Equal("Ban.AlreadyBanned", (await s.Ban(target: petr)).Error?.Code);
        Assert.Single(s.World.Email.Sent);
    }

    [Fact]
    public async Task Failing_email_does_not_undo_the_ban()
    {
        Setup s = new();
        s.World.Email.Fail = true;

        Assert.Equal(new BanOutcome(true, false), (await s.Ban()).Value);
        Assert.DoesNotContain(s.User, s.World.Users.Items);
    }

    [Fact]
    public async Task Failing_eraser_leaves_the_ban_open()
    {
        Setup s = new();
        s.World.ProfileEraser.Failing.Add(s.User.Id);

        Assert.Equal(new BanOutcome(false, true), (await s.Ban()).Value);
        Assert.Equal([s.User.Id], await s.World.Bans.GetUnfinishedAsync(10, Ct));
    }

    [Fact]
    public async Task What_was_saved_during_the_ban_goes_away_with_the_next_job()
    {
        Setup s = new();
        Assert.True((await s.Ban()).Value.Completed);

        // Requests that had checked the user before the ban was stored save only now.
        s.World.ProfileEraser.Written[s.User.Id] = 1;
        Order order = await s.PayOrderAsync(50);

        s.World.Clock.Advance(TimeSpan.FromHours(1));
        await s.Job.Handle(Ct);

        Assert.Empty(s.World.ProfileEraser.Written);
        Assert.Equal(OrderStatus.Cancelled, s.World.Orders.Stored[order.Id].Status);
        Assert.Contains(s.User.Id, s.World.Bans.Finished);
        Assert.Equal(0, await s.Job.Handle(Ct));
    }

    [Fact]
    public async Task Order_that_cannot_be_cancelled_leaves_the_ban_open()
    {
        Setup s = new();
        Order order = await s.PayOrderAsync(50);
        s.World.Clock.Advance(TimeSpan.FromHours(1));
        await s.StoreBanAsync(s.User);
        s.World.Clock.Advance(TimeSpan.FromHours(1));
        s.World.Orders.Conflicts = 3;

        Assert.Equal(0, await s.Job.Handle(Ct));
        Assert.Equal([s.User.Id], await s.World.Bans.GetUnfinishedAsync(10, Ct));

        Assert.Equal(1, await s.Job.Handle(Ct));
        Assert.Equal(OrderStatus.Cancelled, s.World.Orders.Stored[order.Id].Status);
        Assert.Empty(await s.World.Bans.GetUnfinishedAsync(10, Ct));
    }

    [Fact]
    public async Task Closing_the_page_does_not_stop_a_started_ban()
    {
        Setup s = new();
        using CancellationTokenSource page = new();
        s.World.Bans.BeforeBan = page.Cancel;

        Assert.Equal(new BanOutcome(true, true), (await s.Handler.Handle(new BanUserCommand(s.Admin.Id, s.User.Id, "Podvod"), page.Token)).Value);
    }

    [Fact]
    public async Task Reason_with_html_is_shown_as_text()
    {
        Setup s = new();

        await s.Ban(reason: "<b>x</b>\ndruhý řádek");

        Assert.Contains("&lt;b&gt;x&lt;/b&gt;<br>", Assert.Single(s.World.Email.Sent).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Job_finishes_an_interrupted_ban()
    {
        Setup s = new();
        Order order = await s.PayOrderAsync(50);
        await s.StoreBanAsync(s.User);
        s.World.Clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(1, await s.Job.Handle(Ct));

        Assert.Equal(OrderStatus.Cancelled, s.World.Orders.Stored[order.Id].Status);
        Assert.Equal([s.User.Id], s.World.ProfileEraser.Erased);
        Assert.Contains(s.User.Id, s.World.ProfileEraser.ReviewsDeleted);
        Assert.Equal(0, await s.Job.Handle(Ct));
    }

    [Fact]
    public async Task One_failing_ban_does_not_stop_the_others()
    {
        Setup s = new();
        User petr = s.World.AddUser("petr", verified: true).User;
        await s.StoreBanAsync(s.User);
        await s.StoreBanAsync(petr);
        s.World.Clock.Advance(TimeSpan.FromHours(1));
        s.World.ProfileEraser.Failing.Add(s.User.Id);

        Assert.Equal(1, await s.Job.Handle(Ct));
        Assert.Equal([s.User.Id], await s.World.Bans.GetUnfinishedAsync(10, Ct));
    }

    [Fact]
    public async Task Failing_bans_do_not_block_newer_ones()
    {
        Setup s = new();
        for (int i = 0; i < 60; i++)
        {
            User user = s.World.AddUser($"uzivatel{i}", verified: true).User;
            await s.StoreBanAsync(user);
            if (i < 50)
            {
                s.World.ProfileEraser.Failing.Add(user.Id);
            }
        }

        Assert.Equal(10, await s.Job.Handle(Ct));
    }

    private static Task<Result<Guid>> Register(TestWorld world, string userName, string email) =>
        new CreateUserHandler(world.Users, world.Bans, new FakePasswordHasher(), world.Profiles, world.Mailer, world.RateLimiter)
            .Handle(
                new CreateUserCommand { UserName = userName, Email = email, Password = "heslo123", Gender = Gender.Female },
                Ct);

    private sealed class Setup
    {
        private readonly AdminOptions adminOptions = new();

        public Setup()
        {
            (this.User, this.Customer) = this.World.AddUser("jana", verified: true);
            this.Admin = this.AddAdmin("sprava");
        }

        public TestWorld World { get; } = new();

        public User Admin { get; }

        public User User { get; }

        public CustomerProfile Customer { get; }

        public BanUserHandler Handler => new(
            this.World.Users,
            this.World.Bans,
            this.World.BanRules(Options.Create(this.adminOptions)),
            this.World.BanCompleter(),
            this.World.Email,
            this.World.Clock,
            NullLogger<BanUserHandler>.Instance);

        public FinishBansHandler Job => new(this.World.Bans, this.World.BanCompleter(), NullLogger<FinishBansHandler>.Instance);

        /// <summary>
        ///     Leaves the ban as if the application stopped right after storing it.
        /// </summary>
        public async Task StoreBanAsync(User user) =>
            await this.World.Bans.TryBanAsync(
                new AccountBan(user.Id, this.Admin.Id, "Podvod", this.World.Clock.GetUtcNow(), false), user.AuthCredentials.Email, Ct);

        public Task<Result<BanOutcome>> Ban(User? admin = null, User? target = null, string? reason = "Podvod") =>
            this.Handler.Handle(new BanUserCommand((admin ?? this.Admin).Id, (target ?? this.User).Id, reason), Ct);

        public void AssertUntouched()
        {
            Assert.Contains(this.User, this.World.Users.Items);
            Assert.Empty(this.World.Bans.Items);
            Assert.Empty(this.World.Email.Sent);
        }

        public User AddAdmin(string userName)
        {
            User user = this.World.AddUser(userName, verified: true).User;
            this.adminOptions.Emails = [.. this.adminOptions.Emails, user.AuthCredentials.Email];
            return user;
        }

        public PlayerProfile AddPlayer()
        {
            PlayerProfile player = new(Guid.CreateVersion7(), this.User.Id, "jana");
            this.World.Profiles.Players.Add(player);
            return player;
        }

        public async Task<long> BalanceAsync(Guid profileId, AccountKind kind) =>
            (await this.World.Wallets.GetOrOpenAccountAsync(profileId, kind, Ct)).Balance;

        public async Task BuyAsync(Guid customerId, long goins)
        {
            Account paid = await this.World.Wallets.GetOrOpenAccountAsync(customerId, AccountKind.CustomerPaid, Ct);
            await this.World.Wallets.PostAsync(
                LedgerTransaction.TopUp(Guid.CreateVersion7(), goins, paid, this.World.Clock.GetUtcNow()), null, Ct);
        }

        /// <summary>
        ///     A stranger pays the player an order without a fee.
        /// </summary>
        public async Task EarnAsync(Guid playerId, long goins)
        {
            DateTimeOffset now = this.World.Clock.GetUtcNow();
            Guid customer = Guid.CreateVersion7();
            await this.BuyAsync(customer, goins);
            Account paid = await this.World.Wallets.GetOrOpenAccountAsync(customer, AccountKind.CustomerPaid, Ct);
            Account bonus = await this.World.Wallets.GetOrOpenAccountAsync(customer, AccountKind.CustomerBonus, Ct);
            Account earnings = await this.World.Wallets.GetOrOpenAccountAsync(playerId, AccountKind.PlayerEarnings, Ct);
            Guid order = Guid.CreateVersion7();
            EscrowFunding funding = new(goins, []);
            await this.World.Wallets.PostAsync(LedgerTransaction.OrderPayment(order, "Duo", funding, paid, bonus, now), null, Ct);
            await this.World.Wallets.PostAsync(LedgerTransaction.OrderPayout(order, "Duo", funding, 0, earnings, now), null, Ct);
        }

        public async Task<Payout> RequestPayoutAsync(Guid playerId, long goins)
        {
            DateTimeOffset now = this.World.Clock.GetUtcNow();
            Payout payout = new()
            {
                Id = Guid.CreateVersion7(),
                PlayerProfileId = playerId,
                Goins = goins,
                FromBonus = 0,
                CreatedAt = now,
                ProtectedAccount = "tajné",
                AccountEnding = "1234",
            };
            Account earnings = await this.World.Wallets.GetOrOpenAccountAsync(playerId, AccountKind.PlayerEarnings, Ct);
            await this.World.Payouts.AddAsync(payout, LedgerTransaction.Payout(payout.Id, goins, earnings, now), Ct);
            return (await this.World.Payouts.GetAsync(payout.Id, Ct))!;
        }

        /// <summary>
        ///     The customer pays an order with bought Goins; it waits for the player.
        /// </summary>
        public async Task<Order> PayOrderAsync(long price)
        {
            await this.BuyAsync(this.Customer.Id, price);
            DateTimeOffset now = this.World.Clock.GetUtcNow();
            Account paid = await this.World.Wallets.GetOrOpenAccountAsync(this.Customer.Id, AccountKind.CustomerPaid, Ct);
            Account bonus = await this.World.Wallets.GetOrOpenAccountAsync(this.Customer.Id, AccountKind.CustomerBonus, Ct);
            Order order = Order.Place(
                this.Customer.Id, Guid.CreateVersion7(), Guid.CreateVersion7(), "Duo", null, price, 1, 10, now, TimeSpan.FromHours(48));
            LedgerTransaction payment = LedgerTransaction.OrderPayment(order.Id, "Duo", new EscrowFunding(price, []), paid, bonus, now);
            Assert.Equal(OrderWriteOutcome.Saved, await this.World.Orders.PlaceAsync(order, payment, null, Ct));
            return order;
        }
    }
}
