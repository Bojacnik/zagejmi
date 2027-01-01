using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Xunit;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Users.DeleteUser;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Orders;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

public sealed class PayoutTests
{
    private const string AccountNumber = "19-2000145399/0800";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Request_takes_the_goins_and_stores_the_account_encrypted()
    {
        Setup s = new();
        await s.EarnAsync(100, 50);
        await s.EarnAsync(1000);
        s.World.Clock.Advance(TimeSpan.FromDays(14));

        Assert.True((await s.Request(600)).IsSuccess);

        Payout payout = Assert.Single(s.World.Payouts.Stored.Values);
        Assert.Equal(PayoutStatus.Requested, payout.Status);
        Assert.Equal(600, payout.Goins);
        Assert.Equal(35, payout.FromBonus);
        Assert.Equal("5399", payout.AccountEnding);
        Assert.Equal(new PayoutAccount("Eva Nováková", AccountNumber), s.Protector.Unprotect(payout.ProtectedAccount!));
        Assert.Equal(135 + 900 - 600, s.Balance);
    }

    [Theory]
    [InlineData("Payout.TooSmall", 499)]
    [InlineData("Payout.NotEnough", 901)]
    [InlineData("Payout.Account", 600, "2000145398/0800")]
    [InlineData("Payout.Holder", 600, AccountNumber, " ")]
    [InlineData("Payout.Password", 600, AccountNumber, "Eva", "spatne")]
    [InlineData("Payout.Adult", 600, AccountNumber, "Eva", "heslo123", false)]
    public async Task Wrong_requests_change_nothing(
        string error,
        long goins,
        string account = AccountNumber,
        string holder = "Eva",
        string password = "heslo123",
        bool adult = true)
    {
        Setup s = new();
        await s.EarnAsync(1000);
        s.World.Clock.Advance(TimeSpan.FromDays(14));

        Result result = await s.RequestHandler.Handle(
            new RequestPayoutCommand(s.PlayerUser.Id, goins, holder, account, password, adult), Ct);

        Assert.Equal(error, result.Error!.Code);
        Assert.Empty(s.World.Payouts.Stored);
        Assert.Equal(900, s.Balance);
    }

    [Fact]
    public async Task Holder_has_a_length_limit()
    {
        Setup s = new();
        await s.EarnAsync(1000);
        s.World.Clock.Advance(TimeSpan.FromDays(14));

        Assert.Equal("Payout.Holder", (await s.Request(600, holder: new string('a', 101))).Error!.Code);
        Assert.True((await s.Request(600, holder: new string('a', 100))).IsSuccess);
    }

    [Fact]
    public async Task Fresh_earnings_have_to_wait()
    {
        Setup s = new();
        await s.EarnAsync(1000);
        s.World.Clock.Advance(TimeSpan.FromDays(13));
        await s.EarnAsync(200);

        PayoutsView view = (await s.List.Handle(s.PlayerUser.Id, Ct)).Value;
        Assert.Equal((1080, 0), (view.Balance, view.Available));
        Assert.Equal("Payout.NotEnough", (await s.Request(500)).Error!.Code);

        s.World.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(900, (await s.List.Handle(s.PlayerUser.Id, Ct)).Value.Available);
    }

    [Fact]
    public async Task Nothing_can_be_requested_when_turned_off_or_in_ghost_mode()
    {
        Setup s = new(available: false);
        await s.EarnAsync(1000);
        s.World.Clock.Advance(TimeSpan.FromDays(14));
        Assert.Equal("Payout.Unavailable", (await s.Request(600)).Error!.Code);

        s = new();
        await s.EarnAsync(1000);
        s.World.Clock.Advance(TimeSpan.FromDays(14));
        s.PlayerUser.IsGhostMode = true;
        Assert.Equal("User.GhostMode", (await s.Request(600)).Error!.Code);
        Assert.Empty(s.World.Payouts.Stored);
    }

    [Fact]
    public async Task Password_guesses_are_limited_like_sign_in()
    {
        Setup s = new();
        await s.EarnAsync(1000);
        s.World.Clock.Advance(TimeSpan.FromDays(14));
        ErrorDetail? error = null;
        for (int i = 0; i < 200 && error?.Type != ErrorType.TooManyRequests; i++)
        {
            error = (await s.Request(600, password: "spatne")).Error;
        }

        Assert.Equal(ErrorType.TooManyRequests, error!.Type);
        Assert.Equal(ErrorType.TooManyRequests, (await s.Request(600)).Error!.Type);
    }

    [Fact]
    public async Task Only_one_payout_can_be_open()
    {
        Setup s = await Setup.WithRequestAsync(earned: 2000);

        Assert.Equal("Payout.AlreadyOpen", (await s.Request(500)).Error!.Code);
        Assert.Single(s.World.Payouts.Stored);
    }

    [Fact]
    public async Task Player_sees_and_cancels_the_open_payout()
    {
        Setup s = await Setup.WithRequestAsync();
        Assert.Equal(s.Payout.Id, (await s.List.Handle(s.PlayerUser.Id, Ct)).Value.Open!.Id);

        Assert.True((await s.Cancel(s.PlayerUser)).IsSuccess);

        PayoutsView view = (await s.List.Handle(s.PlayerUser.Id, Ct)).Value;
        Assert.Null(view.Open);
        Assert.Equal(PayoutStatus.Cancelled, Assert.Single(view.Closed).Status);
        Assert.Equal(900, view.Available);
        Assert.Equal("Payout.Changed", (await s.Cancel(s.PlayerUser)).Error!.Code);
        Assert.Equal(900, s.Balance);
    }

    [Fact]
    public async Task Someone_elses_payout_does_not_exist()
    {
        Setup s = await Setup.WithRequestAsync();
        User stranger = s.AddPlayer("cizi").User;

        Assert.Equal(ErrorType.NotFound, (await s.Cancel(stranger)).Error!.Type);
        Assert.Equal(PayoutStatus.Requested, s.Payout.Status);
    }

    [Fact]
    public async Task Admin_sends_the_payout_in_two_steps()
    {
        Setup s = await Setup.WithRequestAsync();
        AdminPayoutView waiting = Assert.Single((await s.Open.Handle(s.Admin.Id, Ct)).Value);
        Assert.Equal("Hráčka Eva", waiting.PlayerName);
        Assert.Null(waiting.Account);
        Assert.Equal("Payout.Changed", (await s.Decide(PayoutDecision.MarkPaid)).Error!.Code);

        Assert.True((await s.Decide(PayoutDecision.StartSending)).IsSuccess);
        Assert.Equal(AccountNumber, Assert.Single((await s.Open.Handle(s.Admin.Id, Ct)).Value).Account!.Number);
        Assert.Equal("Payout.Changed", (await s.Cancel(s.PlayerUser)).Error!.Code);

        Assert.True((await s.Decide(PayoutDecision.MarkPaid)).IsSuccess);
        Assert.Equal(PayoutStatus.Paid, s.Payout.Status);
        Assert.Equal("Payout.Changed", (await s.Decide(PayoutDecision.MarkPaid)).Error!.Code);
        Assert.Empty((await s.Open.Handle(s.Admin.Id, Ct)).Value);
        Assert.Equal(300, s.Balance);
    }

    [Fact]
    public async Task Another_admin_has_to_take_over_before_touching_a_started_payout()
    {
        Setup s = await Setup.WithRequestAsync();
        User second = s.AddAdmin("druhy");
        await s.Decide(PayoutDecision.StartSending);

        AdminPayoutView seen = Assert.Single((await s.Open.Handle(second.Id, Ct)).Value);
        Assert.Equal("admin", seen.OtherAdmin);
        Assert.Null(seen.Account);
        Assert.Null(Assert.Single((await s.Open.Handle(s.Admin.Id, Ct)).Value).OtherAdmin);
        Assert.Equal("Payout.OtherAdmin", (await s.Decide(PayoutDecision.MarkPaid, admin: second)).Error!.Code);
        Assert.Equal("Payout.OtherAdmin", (await s.Decide(PayoutDecision.Reject, "Ne.", second)).Error!.Code);
        Assert.Equal(PayoutStatus.Sending, s.Payout.Status);

        Assert.True((await s.Decide(PayoutDecision.TakeOver, admin: second)).IsSuccess);
        Assert.Equal(AccountNumber, Assert.Single((await s.Open.Handle(second.Id, Ct)).Value).Account!.Number);
        Assert.Equal("druhy", Assert.Single((await s.Open.Handle(s.Admin.Id, Ct)).Value).OtherAdmin);
        Assert.Equal("Payout.OtherAdmin", (await s.Decide(PayoutDecision.MarkPaid)).Error!.Code);
        Assert.True((await s.Decide(PayoutDecision.MarkPaid, admin: second)).IsSuccess);
    }

    [Fact]
    public async Task Only_a_started_payout_can_be_taken_over()
    {
        Setup s = await Setup.WithRequestAsync();
        Assert.Equal("Payout.Changed", (await s.Decide(PayoutDecision.TakeOver)).Error!.Code);
        Assert.Equal(PayoutStatus.Requested, s.Payout.Status);
    }

    [Fact]
    public async Task Admin_rejects_with_a_reason()
    {
        Setup s = await Setup.WithRequestAsync();
        Assert.Equal("Payout.Reason", (await s.Decide(PayoutDecision.Reject, " ")).Error!.Code);
        Assert.Equal("Payout.Reason", (await s.Decide(PayoutDecision.Reject, new string('a', 501))).Error!.Code);

        await s.Decide(PayoutDecision.StartSending);
        Assert.True((await s.Decide(PayoutDecision.Reject, "Účet neexistuje.")).IsSuccess);

        Assert.Equal("Účet neexistuje.", s.Payout.RejectReason);
        Assert.Equal(900, s.Balance);
    }

    [Fact]
    public async Task Unreadable_account_can_still_be_rejected()
    {
        Setup s = await Setup.WithRequestAsync();
        await s.Decide(PayoutDecision.StartSending);
        s.Protector.LoseKeys();

        Assert.Null(Assert.Single((await s.Open.Handle(s.Admin.Id, Ct)).Value).Account);
        Assert.True((await s.Decide(PayoutDecision.Reject, "Zadej účet znovu.")).IsSuccess);
    }

    [Fact]
    public async Task Only_an_admin_decides_and_never_about_their_own_payout()
    {
        Setup s = await Setup.WithRequestAsync();
        Assert.Equal(ErrorType.Forbidden, (await s.Open.Handle(s.PlayerUser.Id, Ct)).Error!.Type);
        Assert.Equal("Admin.Required", (await s.Decide(PayoutDecision.StartSending, admin: s.PlayerUser)).Error!.Code);

        s.AdminOptions.Emails = [s.PlayerUser.AuthCredentials.Email];
        Assert.Equal("Payout.Own", (await s.Decide(PayoutDecision.StartSending, admin: s.PlayerUser)).Error!.Code);
        Assert.Equal(PayoutStatus.Requested, s.Payout.Status);
    }

    [Fact]
    public async Task Losing_against_someone_faster_changes_nothing()
    {
        Setup s = await Setup.WithRequestAsync();
        s.World.Payouts.BeforeSave = () => s.Cancel(s.PlayerUser);

        Assert.Equal("Payout.Changed", (await s.Decide(PayoutDecision.StartSending)).Error!.Code);
        Assert.Equal(PayoutStatus.Cancelled, s.Payout.Status);
        Assert.Equal(900, s.Balance);
    }

    [Fact]
    public async Task Account_with_an_open_payout_cannot_be_deleted()
    {
        Setup s = await Setup.WithRequestAsync();

        Assert.Equal("User.OpenPayout", (await s.Delete(forfeit: true)).Error!.Code);
        Assert.Contains(s.PlayerUser, s.World.Users.Items);
    }

    [Fact]
    public async Task Request_stored_after_the_account_was_deleted_is_taken_back()
    {
        Setup s = new();
        await s.EarnAsync(1000);
        s.World.Clock.Advance(TimeSpan.FromDays(14));
        s.World.Payouts.BeforeAdd = async () => Assert.True((await s.Delete(forfeit: true)).IsSuccess);

        Assert.Equal(ErrorType.NotFound, (await s.Request(600)).Error?.Type);
        s.AssertTakenBack();
    }

    [Fact]
    public async Task Request_stored_while_the_account_is_being_deleted_is_taken_back()
    {
        Setup s = new();
        await s.EarnAsync(1000);
        s.World.Clock.Advance(TimeSpan.FromDays(14));
        s.World.Users.BeforeRemove = async () =>
        {
            Assert.True((await s.Request(600)).IsSuccess);

            // The email job saves the payout at the same moment.
            s.World.Payouts.BeforeSave = () => s.World.Payouts.SaveAsync(s.Payout with { NotifiedStatus = s.Payout.Status }, null, Ct);
        };

        Assert.True((await s.Delete(forfeit: true)).IsSuccess);
        s.AssertTakenBack();
    }

    [Fact]
    public async Task Deleting_an_account_with_earnings_has_to_be_confirmed()
    {
        Setup s = new();
        await s.EarnAsync(100);

        ErrorDetail error = (await s.Delete(forfeit: false)).Error!;
        Assert.Equal("User.UnpaidEarnings", error.Code);
        Assert.Contains("90", error.Message, StringComparison.Ordinal);
        Assert.Contains(s.PlayerUser, s.World.Users.Items);

        Assert.True((await s.Delete(forfeit: true)).IsSuccess);
        Assert.DoesNotContain(s.PlayerUser, s.World.Users.Items);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deleting_an_account_with_an_unconfirmed_order_has_to_be_confirmed(bool disputed)
    {
        Setup s = new();
        await s.FinishOrderAsync(1000, disputed);

        ErrorDetail error = (await s.Delete(forfeit: false)).Error!;
        Assert.Equal("User.UnpaidEarnings", error.Code);
        Assert.Contains("900", error.Message, StringComparison.Ordinal);
        Assert.Contains(s.PlayerUser, s.World.Users.Items);

        Assert.True((await s.Delete(forfeit: true)).IsSuccess);
    }

    private sealed class Setup
    {
        private readonly PlayerProfile player;
        private readonly IOptions<AdminOptions> admins;

        public Setup(bool available = true)
        {
            this.Admin = this.World.AddUser("admin", verified: true).User;
            this.AdminOptions = new AdminOptions { Emails = [this.Admin.AuthCredentials.Email] };
            this.admins = Options.Create(this.AdminOptions);
            (this.PlayerUser, this.player) = this.AddPlayer("eva", "Hráčka Eva");
            this.RequestHandler = new RequestPayoutHandler(
                this.World.Users,
                this.World.Profiles,
                this.World.Wallets,
                this.World.Payouts,
                this.Protector,
                new PayoutAccess(available),
                new FakePasswordHasher(),
                this.World.RateLimiter,
                this.World.Clock);
        }

        public TestWorld World { get; } = new();

        public FakePayoutAccountProtector Protector { get; } = new();

        public AdminOptions AdminOptions { get; }

        public User Admin { get; }

        public User PlayerUser { get; }

        public RequestPayoutHandler RequestHandler { get; }

        public GetPayoutsHandler List =>
            new(this.World.Users, this.World.Profiles, this.World.Wallets, this.World.Payouts, this.World.Clock);

        public GetOpenPayoutsHandler Open =>
            new(this.World.Users, this.World.Profiles, this.World.Payouts, this.Protector, this.admins);

        public Payout Payout => this.World.Payouts.Stored.Values.Single();

        public long Balance => this.World.Wallets.Accounts
            .Single(a => a.OwnerProfileId == this.player.Id && a.Kind == AccountKind.PlayerEarnings).Balance;

        public static async Task<Setup> WithRequestAsync(long earned = 1000)
        {
            Setup s = new();
            await s.EarnAsync(earned);
            s.World.Clock.Advance(TimeSpan.FromDays(14));
            Assert.True((await s.Request(600)).IsSuccess);
            return s;
        }

        public (User User, PlayerProfile Player) AddPlayer(string userName, string? name = null)
        {
            User user = this.World.AddUser(userName, verified: true).User;
            PlayerProfile profile = new(Guid.CreateVersion7(), user.Id, name ?? userName);
            this.World.Profiles.Players.Add(profile);
            return (user, profile);
        }

        /// <summary>
        ///     Completes an order of the player now; the fee is 10 %.
        /// </summary>
        public async Task EarnAsync(long paid, long bonus = 0)
        {
            DateTimeOffset now = this.World.Clock.GetUtcNow();
            Guid customer = Guid.CreateVersion7();
            Account customerPaid = await this.World.Wallets.GetOrOpenAccountAsync(customer, AccountKind.CustomerPaid, Ct);
            Account customerBonus = await this.World.Wallets.GetOrOpenAccountAsync(customer, AccountKind.CustomerBonus, Ct);
            Account earnings = await this.World.Wallets.GetOrOpenAccountAsync(this.player.Id, AccountKind.PlayerEarnings, Ct);
            List<BonusPart> parts = [];
            if (bonus > 0)
            {
                BonusGrant grant = BonusGrant.Create(customer, new Goin(bonus), "Bonus", now, BonusGrant.DefaultLifetime);
                await this.World.Wallets.PostAsync(LedgerTransaction.Reward(grant, customerBonus, $"test:{grant.Id}"), grant, Ct);
                parts.Add(new BonusPart(grant.Id, bonus));
            }

            EscrowFunding funding = new(paid, parts);
            Guid order = Guid.CreateVersion7();
            await this.World.Wallets.PostAsync(LedgerTransaction.TopUp(order, paid, customerPaid, now), null, Ct);
            await this.World.Wallets.PostAsync(
                LedgerTransaction.OrderPayment(order, "Duo", funding, customerPaid, customerBonus, now), null, Ct);
            await this.World.Wallets.PostAsync(
                LedgerTransaction.OrderPayout(order, "Duo", funding, funding.Total / 10, earnings, now), null, Ct);
        }

        public void AssertTakenBack()
        {
            Assert.DoesNotContain(this.PlayerUser, this.World.Users.Items);
            Assert.Equal(PayoutStatus.Cancelled, this.Payout.Status);
            Assert.Null(this.Payout.ProtectedAccount);
            Assert.Equal(900, this.Balance);
        }

        public User AddAdmin(string userName)
        {
            User user = this.World.AddUser(userName, verified: true).User;
            this.AdminOptions.Emails = [.. this.AdminOptions.Emails, user.AuthCredentials.Email];
            return user;
        }

        /// <summary>
        ///     Stores an order the player ended and the customer has not confirmed; the fee is 10 %.
        /// </summary>
        public async Task FinishOrderAsync(long total, bool disputed)
        {
            DateTimeOffset now = this.World.Clock.GetUtcNow();
            OrderSnapshot order = new(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                this.player.Id,
                Guid.CreateVersion7(),
                "Duo",
                null,
                total,
                1,
                total,
                total / 10,
                false,
                disputed ? OrderStatus.Disputed : OrderStatus.Finished,
                OrderOutcome.Delivered,
                null,
                now,
                now,
                now,
                now,
                now.AddDays(3),
                disputed ? now : null,
                disputed ? "Nic neproběhlo." : null,
                null,
                null);
            await this.World.Orders.PlaceAsync(Order.Restore(order), null, null, Ct);
        }

        public Task<Result> Request(long goins, string password = "heslo123", string holder = "Eva Nováková") =>
            this.RequestHandler.Handle(
                new RequestPayoutCommand(this.PlayerUser.Id, goins, holder, AccountNumber, password, true), Ct);

        public Task<Result> Cancel(User user) =>
            new CancelPayoutHandler(this.World.Users, this.World.Profiles, this.World.Wallets, this.World.Payouts, this.World.Clock)
                .Handle(new CancelPayoutCommand(user.Id, this.Payout.Id), Ct);

        public Task<Result> Decide(PayoutDecision decision, string? reason = null, User? admin = null) =>
            new DecidePayoutHandler(
                    this.World.Users, this.World.Profiles, this.World.Wallets, this.World.Payouts, this.World.Clock, this.admins)
                .Handle(new DecidePayoutCommand((admin ?? this.Admin).Id, this.Payout.Id, decision, reason), Ct);

        public Task<Result> Delete(bool forfeit) =>
            new DeleteUserHandler(
                    this.World.Users,
                    this.World.Profiles,
                    this.World.Orders,
                    this.World.Orders,
                    new OrderMoney(this.World.Orders, this.World.Wallets, Options.Create(new OrderOptions())),
                    this.World.Wallets,
                    this.World.Payouts,
                    new FakePasswordHasher(),
                    this.World.RateLimiter,
                    this.World.Clock)
                .Handle(
                    new DeleteUserCommand { Id = this.PlayerUser.Id, Password = "heslo123", ForfeitEarnings = forfeit }, Ct);
    }
}
