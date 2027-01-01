using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.PlaceOrder;
using Zagejmi.Application.Wallets.GetWallet;
using Zagejmi.Application.Wallets.TopUps;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

public sealed class TopUpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Starting_opens_a_payment_page_for_the_price_of_the_package()
    {
        Setup s = new();

        Result<Uri> page = await s.Start.Handle(new StartTopUpCommand(s.User.Id, 250, "/players/1?order=2"), Ct);

        TopUp topUp = Assert.Single(s.World.TopUps.Stored.Values);
        Assert.Equal($"https://pay.example.test/{topUp.SessionId}", page.Value.ToString());
        Assert.Equal(25_000, topUp.PriceHalere);
        Assert.Equal(TopUpStatus.Open, topUp.Status);
        Assert.Equal(
            $"https://zagejmi.example.test/wallet/top-up?paid={topUp.Id}&ReturnUrl=%2Fplayers%2F1%3Forder%3D2",
            s.Gateway.Opened.Single().PaidUrl);
        Assert.Equal(
            "https://zagejmi.example.test/wallet/top-up?cancelled=true&package=250&ReturnUrl=%2Fplayers%2F1%3Forder%3D2",
            s.Gateway.Opened.Single().CancelledUrl);
        Assert.Equal(0, s.Balance);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    [InlineData(101)]
    public async Task Only_the_offered_packages_can_be_bought(long goins)
    {
        Setup s = new();

        Assert.Equal("TopUp.Package", (await s.Start.Handle(new StartTopUpCommand(s.User.Id, goins), Ct)).Error!.Code);
        Assert.Empty(s.World.TopUps.Stored);
    }

    [Fact]
    public async Task Nothing_starts_when_turned_off_in_ghost_mode_or_too_often()
    {
        Setup s = new();
        s.Gateway.IsAvailable = false;
        Assert.Equal("TopUp.Unavailable", (await s.Start.Handle(new StartTopUpCommand(s.User.Id, 100), Ct)).Error!.Code);

        s.Gateway.IsAvailable = true;
        for (int i = 0; i < 10; i++)
        {
            Assert.True((await s.Start.Handle(new StartTopUpCommand(s.User.Id, 100), Ct)).IsSuccess);
        }

        Assert.Equal("TopUp.TooMany", (await s.Start.Handle(new StartTopUpCommand(s.User.Id, 100), Ct)).Error!.Code);
        s.World.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.True((await s.Start.Handle(new StartTopUpCommand(s.User.Id, 100), Ct)).IsSuccess);

        s.User.IsGhostMode = true;
        Assert.Equal("User.GhostMode", (await s.Start.Handle(new StartTopUpCommand(s.User.Id, 100), Ct)).Error!.Code);
    }

    [Fact]
    public async Task A_provider_outage_is_reported_without_an_exception()
    {
        Setup s = new();
        s.Gateway.Fail = true;

        Assert.Equal("TopUp.GatewayDown", (await s.Start.Handle(new StartTopUpCommand(s.User.Id, 100), Ct)).Error!.Code);
    }

    [Fact]
    public async Task A_payment_is_credited_once_however_often_it_is_announced()
    {
        Setup s = new();
        TopUp topUp = await s.StartAsync(250);

        await s.Sync.HandleNoticeAsync(new PaymentNotice(topUp.Id, null), Ct);
        Assert.Equal(0, s.Balance);

        s.SetPayment(topUp, paid: true);
        await s.Sync.HandleNoticeAsync(new PaymentNotice(topUp.Id, null), Ct);
        await s.Sync.HandleNoticeAsync(new PaymentNotice(topUp.Id, null), Ct);
        Result<TopUp> seen = await s.Sync.HandleForUserAsync(s.User.Id, topUp.Id, Ct);

        Assert.Equal(TopUpStatus.Paid, seen.Value.Status);
        Assert.Equal(250, s.Balance);
        Assert.Equal(-250, s.World.Wallets.Balance(SystemAccounts.TopUpClearingId));
        Assert.Single(s.World.Wallets.Posted);
    }

    [Fact]
    public async Task Two_lookups_at_once_credit_once()
    {
        Setup s = new();
        TopUp topUp = await s.StartAsync(250);
        s.SetPayment(topUp, paid: true);
        s.World.TopUps.BeforeSave = () => s.Sync.Handle(topUp.Id, Ct);

        await s.Sync.Handle(topUp.Id, Ct);

        Assert.Equal(250, s.Balance);
    }

    [Theory]
    [InlineData(24_900, "czk", false)]
    [InlineData(25_000, "eur", false)]
    [InlineData(25_000, "czk", true)]
    public async Task A_payment_that_does_not_match_credits_nothing(long amount, string currency, bool live)
    {
        Setup s = new();
        TopUp topUp = await s.StartAsync(250);
        s.Gateway.Payments[topUp.SessionId!] = new PaymentState(TopUpStatus.Paid, live, currency, amount, "pi_1", 0);

        await s.Sync.Handle(topUp.Id, Ct);

        Assert.Equal(0, s.Balance);
        Assert.Equal(TopUpStatus.Open, s.World.TopUps.Stored[topUp.Id].Status);
    }

    [Fact]
    public async Task Another_customer_cannot_see_the_top_up()
    {
        Setup s = new();
        TopUp topUp = await s.StartAsync(100);
        (User other, _) = s.World.AddUser("petr", verified: true);

        Assert.Equal(ErrorType.NotFound, (await s.Sync.HandleForUserAsync(other.Id, topUp.Id, Ct)).Error!.Type);
    }

    [Fact]
    public async Task The_job_finishes_payments_whose_message_got_lost()
    {
        Setup s = new();
        TopUp paid = await s.StartAsync(100);
        TopUp left = await s.StartAsync(100);
        s.SetPayment(paid, paid: true);
        s.Gateway.Payments[left.SessionId!] = s.Gateway.Payments[left.SessionId!] with { Status = TopUpStatus.Expired };

        await s.Process.Handle(Ct);
        Assert.Equal(0, s.Balance);

        s.World.Clock.Advance(TimeSpan.FromMinutes(6));
        await s.Process.Handle(Ct);

        Assert.Equal(100, s.Balance);
        Assert.Equal(TopUpStatus.Expired, s.World.TopUps.Stored[left.Id].Status);
    }

    [Fact]
    public async Task A_refund_takes_the_goins_back()
    {
        Setup s = new();
        TopUp topUp = await s.PayAsync(250);

        s.SetPayment(topUp, paid: true, returned: 10_050);
        await s.Sync.HandleNoticeAsync(new PaymentNotice(null, $"pi_{topUp.Id}"), Ct);

        // 100.50 CZK: a started Goin counts as a whole one.
        Assert.Equal(149, s.Balance);
        Assert.Equal(0, s.World.TopUps.Stored[topUp.Id].Debt);
    }

    [Fact]
    public async Task Spent_goins_become_a_debt_that_blocks_orders_until_it_is_paid()
    {
        Setup s = new();
        TopUp topUp = await s.PayAsync(250);
        Guid order = (await s.OrderAsync(200)).Value;
        Assert.NotEqual(Guid.Empty, order);

        s.SetPayment(topUp, paid: true, returned: 25_000);
        await s.Sync.Handle(topUp.Id, Ct);
        Assert.Equal(0, s.Balance);
        Assert.Equal(200, s.World.TopUps.Stored[topUp.Id].Debt);

        WalletView wallet = (await new GetWalletHandler(
            s.World.Users, s.World.Profiles, s.World.Wallets, s.World.TopUps, s.World.Clock)
            .Handle(new GetWalletQuery(s.User.Id, ProfileType.Customer), Ct)).Value;
        Assert.Equal(200, wallet.Debt);
        Assert.Equal(200, wallet.MissingFor(0));
        Assert.Equal(330, wallet.MissingFor(130));

        Result<Guid> blocked = await s.OrderAsync(0);
        Assert.Equal("Order.Debt", blocked.Error!.Code);
        Assert.Contains("200 Goinů", blocked.Error.Message, StringComparison.Ordinal);

        await s.Process.Handle(Ct);
        await s.Process.Handle(Ct);
        (string to, _, string body) = Assert.Single(s.World.Email.Sent);
        Assert.Equal("admin@example.test", to);
        Assert.Contains("jana", body, StringComparison.Ordinal);
        Assert.Contains("200 Goinů", body, StringComparison.Ordinal);

        await s.PayAsync(250);
        Assert.Equal(50, s.Balance);
        Assert.True((await s.OrderAsync(0)).IsSuccess);
    }

    [Fact]
    public async Task A_won_dispute_gives_the_goins_back()
    {
        Setup s = new();
        TopUp topUp = await s.PayAsync(250);
        s.SetPayment(topUp, paid: true, returned: 25_000);
        await s.Sync.Handle(topUp.Id, Ct);
        Assert.Equal(0, s.Balance);

        s.SetPayment(topUp, paid: true);
        await s.Sync.Handle(topUp.Id, Ct);
        Assert.Equal(250, s.Balance);

        // And a second dispute takes them again.
        s.SetPayment(topUp, paid: true, returned: 25_000);
        await s.Sync.Handle(topUp.Id, Ct);
        Assert.Equal(0, s.Balance);
    }

    [Fact]
    public async Task Offers_say_how_long_they_last_when_there_are_enough_prices()
    {
        Setup s = new();
        GetTopUpOffersHandler offers = new(s.World.Profiles, s.Gateway);
        Assert.All(await offers.Handle(Ct), o => Assert.Null(o.Hours));

        foreach (long price in new long[] { 0, 90, 150, 400 })
        {
            s.World.Profiles.Services.Add(new PlayerService
            {
                Id = Guid.CreateVersion7(),
                PlayerProfileId = Guid.CreateVersion7(),
                Name = "Duo",
                PriceUnit = "/ hodina",
                Price = price,
            });
        }

        Assert.Equal(
            [(100, 100, null), (250, 250, 1L), (500, 500, 3L), (1000, 1000, 6L)],
            (await offers.Handle(Ct)).Select(o => (o.Goins, o.PriceCzk, o.Hours)));
        s.Gateway.IsAvailable = false;
        Assert.Empty(await offers.Handle(Ct));
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 100)]
    [InlineData(101, 250)]
    [InlineData(5000, 1000)]
    public void The_smallest_sufficient_package_is_suggested(long missing, long expected)
    {
        Assert.Equal(expected, GetTopUpOffersHandler.Suggest(missing));
    }

    private sealed class Setup
    {
        public Setup()
        {
            (this.User, this.Customer) = this.World.AddUser("jana", verified: true);
            this.World.AddUser("admin", verified: true);
            this.Start = new StartTopUpHandler(
                this.World.Users,
                this.World.Profiles,
                this.World.TopUps,
                this.Gateway,
                new FakeSiteLinks(),
                this.World.Clock,
                NullLogger<StartTopUpHandler>.Instance);
            this.Sync = new SyncTopUpHandler(
                this.World.Profiles,
                this.World.Wallets,
                this.World.TopUps,
                this.Gateway,
                this.World.Clock,
                NullLogger<SyncTopUpHandler>.Instance);
            this.Process = new ProcessTopUpsHandler(
                this.World.TopUps,
                this.Sync,
                this.Gateway,
                this.World.Users,
                this.World.Profiles,
                this.World.Email,
                this.World.Clock,
                Options.Create(new AdminOptions { Emails = ["admin@example.test"] }),
                NullLogger<ProcessTopUpsHandler>.Instance);
        }

        public TestWorld World { get; } = new();

        public FakePaymentGateway Gateway { get; } = new();

        public User User { get; }

        public CustomerProfile Customer { get; }

        public StartTopUpHandler Start { get; }

        public SyncTopUpHandler Sync { get; }

        public ProcessTopUpsHandler Process { get; }

        public long Balance => this.World.Wallets.Accounts
            .FirstOrDefault(a => a.OwnerProfileId == this.Customer.Id && a.Kind == AccountKind.CustomerPaid)?.Balance ?? 0;

        public async Task<TopUp> StartAsync(long goins)
        {
            Assert.True((await this.Start.Handle(new StartTopUpCommand(this.User.Id, goins), Ct)).IsSuccess);
            return this.World.TopUps.Stored[this.Gateway.Opened[^1].TopUp.Id];
        }

        public async Task<TopUp> PayAsync(long goins)
        {
            TopUp topUp = await this.StartAsync(goins);
            this.SetPayment(topUp, paid: true);
            await this.Sync.Handle(topUp.Id, Ct);
            return topUp;
        }

        public void SetPayment(TopUp topUp, bool paid, long returned = 0)
        {
            this.Gateway.Payments[topUp.SessionId!] = new PaymentState(
                paid ? TopUpStatus.Paid : TopUpStatus.Open, false, "czk", topUp.PriceHalere, $"pi_{topUp.Id}", returned);
        }

        public Task<Result<Guid>> OrderAsync(long price)
        {
            (User playerUser, _) = this.World.AddUser($"eva{Guid.NewGuid():N}", verified: true);
            PlayerProfile player = new(Guid.CreateVersion7(), playerUser.Id, "Eva");
            this.World.Profiles.Players.Add(player);
            PlayerService service = new()
            {
                Id = Guid.CreateVersion7(),
                PlayerProfileId = player.Id,
                Name = "Duo",
                Price = price,
            };
            this.World.Profiles.Services.Add(service);
            IOptions<OrderOptions> options = Options.Create(new OrderOptions());
            PlaceOrderHandler place = new(
                this.World.Users,
                this.World.Profiles,
                this.World.Wallets,
                this.World.Orders,
                this.World.TopUps,
                new OrderMoney(this.World.Orders, this.World.Wallets, options),
                this.World.Clock,
                options);
            return place.Handle(new PlaceOrderCommand(this.User.Id, service.Id, 1, price, null), Ct);
        }
    }
}
