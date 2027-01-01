using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Orders.Messages;
using Zagejmi.Application.Orders.Notices;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Domain.Orders;
using Zagejmi.Domain.Wallets;
using Zagejmi.Infrastructure.Wallets.Ctx;
using Zagejmi.Infrastructure.Wallets.Repositories;

namespace Zagejmi.Infrastructure.Tests.Wallets;

/// <summary>
///     Runs the order storage against a real PostgreSQL (set ZAGEJMI_TEST_POSTGRES, see <see cref="WalletRepositoryTests" />):
///     order changes and their money commit together, and a change from a stale state is refused.
/// </summary>
public sealed class OrderRepositoryTests : IAsyncLifetime
{
    private const string ConnectionVariable = "ZAGEJMI_TEST_POSTGRES";

    private static readonly DateTimeOffset Now = new(2026, 11, 14, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan AcceptWindow = TimeSpan.FromHours(48);
    private static readonly TimeSpan ConfirmWindow = TimeSpan.FromHours(72);

    private readonly string? serverConnection = Environment.GetEnvironmentVariable(ConnectionVariable);
    private readonly string databaseName = $"zagejmi_test_{Guid.NewGuid():N}";
    private TestContextFactory? factory;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (this.serverConnection is null)
        {
            return;
        }

        string connection = new NpgsqlConnectionStringBuilder(this.serverConnection) { Database = this.databaseName }
            .ConnectionString;
        this.factory = new TestContextFactory(connection);
        await using WalletsContext context = this.factory.CreateDbContext();
        await context.Database.MigrateAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (this.factory is null)
        {
            return;
        }

        await using WalletsContext context = this.factory.CreateDbContext();
        await context.Database.EnsureDeletedAsync(Ct);
    }

    [Fact]
    public async Task Placing_and_refunding_moves_bonus_goins_through_escrow_and_back()
    {
        (WalletRepository wallets, OrderRepository orders) = this.CreateRepositories();
        Customer customer = await CustomerWithBonusAsync(wallets, 80);
        Order order = NewOrder(customer.ProfileId, unitPrice: 30, quantity: 2);

        Assert.Equal(OrderWriteOutcome.Saved, await orders.PlaceAsync(order, Payment(order, customer, 60), null, Ct));
        Assert.Equal(20, await BalanceAsync(wallets, customer.ProfileId, AccountKind.CustomerBonus));

        EscrowFunding funding = await orders.GetEscrowFundingAsync(order.Id, Ct);
        Assert.Equal(0, funding.Paid);
        Assert.Equal([new BonusPart(customer.Grant.Id, 60)], funding.Bonus);

        Order.MoneyMove move = order.Decline(Now.AddHours(1));
        LedgerTransaction refund = LedgerTransaction.OrderRefund(
            order.Id, order.ServiceName, funding, customer.Paid, customer.Bonus, Now.AddHours(1));
        Assert.Equal(Order.MoneyMove.Refund, move);
        Assert.Equal(
            OrderWriteOutcome.Saved,
            await orders.SaveTransitionAsync(order, OrderStatus.Pending, refund, null, Ct));

        Assert.Equal(OrderStatus.Cancelled, (await orders.GetAsync(order.Id, Ct))!.Status);
        Assert.Equal(80, await BalanceAsync(wallets, customer.ProfileId, AccountKind.CustomerBonus));
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task Change_from_a_stale_state_stores_neither_the_order_nor_the_money()
    {
        (WalletRepository wallets, OrderRepository orders) = this.CreateRepositories();
        Customer customer = await CustomerWithBonusAsync(wallets, 50);
        Order order = NewOrder(customer.ProfileId, unitPrice: 50);
        await orders.PlaceAsync(order, Payment(order, customer, 50), null, Ct);

        // The player accepts…
        Order accepted = (await orders.GetAsync(order.Id, Ct))!;
        accepted.Accept(Now.AddHours(1));
        Assert.Equal(OrderWriteOutcome.Saved, await orders.SaveTransitionAsync(accepted, OrderStatus.Pending, null, null, Ct));

        // …while the customer's cancel was prepared from the old Pending state.
        order.CancelByCustomer(Now.AddHours(1));
        LedgerTransaction refund = LedgerTransaction.OrderRefund(
            order.Id, order.ServiceName, await orders.GetEscrowFundingAsync(order.Id, Ct), customer.Paid, customer.Bonus, Now);
        Assert.Equal(
            OrderWriteOutcome.StateChanged,
            await orders.SaveTransitionAsync(order, OrderStatus.Pending, refund, null, Ct));

        Assert.Equal(OrderStatus.Active, (await orders.GetAsync(order.Id, Ct))!.Status);
        Assert.Equal(0, await BalanceAsync(wallets, customer.ProfileId, AccountKind.CustomerBonus));
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task Emails_are_stored_with_the_change_and_only_when_it_wins()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        OrderNoticeRepository notices = new(this.factory!);
        Order order = NewOrder(Guid.CreateVersion7(), 0);
        await orders.PlaceAsync(order, null, null, Ct);

        DueOrderNotice placed = Assert.Single(await notices.GetDueAsync(Now, 10, Ct));
        Assert.Equal((order.Id, OrderNoticeKind.Placed, OrderNoticeRecipient.Player, 0), (placed.OrderId, placed.Kind, placed.Recipient, placed.Attempts));

        // A failed attempt moves it later, a finished one never comes back; the reminder waits for its time.
        await notices.RetryAsync(placed.Id, Now.AddMinutes(1), Ct);
        Assert.Empty(await notices.GetDueAsync(Now, 10, Ct));
        Assert.Equal(1, Assert.Single(await notices.GetDueAsync(Now.AddMinutes(1), 10, Ct)).Attempts);
        await notices.CompleteAsync(placed.Id, OrderNoticeResult.Sent, Now.AddMinutes(1), Ct);
        Assert.Equal(
            [OrderNoticeKind.AcceptReminder],
            (await notices.GetDueAsync(Now + AcceptWindow, 10, Ct)).Select(n => n.Kind));

        Order stale = (await orders.GetAsync(order.Id, Ct))!;
        order.Accept(Now);
        await orders.SaveTransitionAsync(order, OrderStatus.Pending, null, null, Ct);
        stale.CancelByCustomer(Now);
        Assert.Equal(OrderWriteOutcome.StateChanged, await orders.SaveTransitionAsync(stale, OrderStatus.Pending, null, null, Ct));
        Assert.Equal([OrderNoticeKind.Accepted], (await notices.GetDueAsync(Now, 10, Ct)).Select(n => n.Kind));
    }

    [Fact]
    public async Task Message_asks_for_one_email_until_it_is_read_and_only_its_reader_can_read_it()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        OrderMessageRepository messages = new(this.factory!);
        Order order = NewOrder(Guid.CreateVersion7(), 0);
        await orders.PlaceAsync(order, null, Message(order, OrderRole.Customer, "Dnes večer"), Ct);
        Assert.Equal(0, await MessageEmailsAsync()); // the email about the new order is enough

        await messages.AddAsync(Message(order, OrderRole.Player, "Můžu v 19"), Ct);
        await messages.AddAsync(Message(order, OrderRole.Player, "nebo ve 20"), Ct);
        Assert.Equal(1, await MessageEmailsAsync());

        IReadOnlyList<OrderMessage> thread = await messages.GetAsync([order.Id], Ct);
        Assert.Equal(["Dnes večer", "Můžu v 19", "nebo ve 20"], thread.Select(m => m.Text));
        Guid[] ids = [.. thread.Select(m => m.Id)];

        await messages.MarkReadAsync(ids, OrderRole.Customer, Guid.CreateVersion7(), Now, Ct); // somebody else
        Assert.True(await messages.HasUnreadAsync(order.Id, OrderRole.Customer, Ct));
        await messages.MarkReadAsync(ids, OrderRole.Customer, order.CustomerProfileId, Now, Ct);
        Assert.False(await messages.HasUnreadAsync(order.Id, OrderRole.Customer, Ct));
        Assert.True(await messages.HasUnreadAsync(order.Id, OrderRole.Player, Ct));

        await messages.AddAsync(Message(order, OrderRole.Player, "Tak co?"), Ct);
        Assert.Equal(2, await MessageEmailsAsync());

        async Task<int> MessageEmailsAsync()
        {
            await using WalletsContext context = this.factory!.CreateDbContext();
            return await context.OrderNotices.CountAsync(n => n.Kind == OrderNoticeKind.Message, Ct);
        }
    }

    [Fact]
    public async Task Closed_order_takes_no_messages_and_loses_those_of_a_deleted_account()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        OrderMessageRepository messages = new(this.factory!);
        Order closed = NewOrder(Guid.CreateVersion7(), 0);
        Order open = NewOrder(closed.CustomerProfileId, 0);
        foreach (Order order in new[] { closed, open })
        {
            await orders.PlaceAsync(order, null, Message(order, OrderRole.Customer, "Můj Discord"), Ct);
            await messages.AddAsync(Message(order, OrderRole.Player, "Díky"), Ct);
        }

        closed.CancelByCustomer(Now);
        await orders.SaveTransitionAsync(closed, OrderStatus.Pending, null, null, Ct);
        Assert.Equal(OrderMessageOutcome.OrderClosed, await messages.AddAsync(Message(closed, OrderRole.Player, "Haló?"), Ct));

        await messages.RemoveFromClosedAsync([closed.CustomerProfileId], Ct);
        Assert.Equal(["Díky"], (await messages.GetAsync([closed.Id], Ct)).Select(m => m.Text));
        Assert.Equal(2, (await messages.GetAsync([open.Id], Ct)).Count);
    }

    [Fact]
    public async Task Order_takes_a_limited_number_of_messages()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        OrderMessageRepository messages = new(this.factory!);
        Order order = NewOrder(Guid.CreateVersion7(), 0);
        await orders.PlaceAsync(order, null, null, Ct);
        await using (WalletsContext context = this.factory!.CreateDbContext())
        {
            context.OrderMessages.AddRange(Enumerable.Range(0, OrderMessage.MaxPerOrder)
                .Select(_ => OrderMessageRepository.ToRecord(Message(order, OrderRole.Customer, "x"))));
            await context.SaveChangesAsync(Ct);
        }

        Assert.Equal(OrderMessageOutcome.TooMany, await messages.AddAsync(Message(order, OrderRole.Player, "Moc"), Ct));
    }

    [Fact]
    public async Task Payout_of_a_bonus_paid_order_gives_the_player_paid_goins_from_the_promo_budget()
    {
        (WalletRepository wallets, OrderRepository orders) = this.CreateRepositories();
        Customer customer = await CustomerWithBonusAsync(wallets, 100);
        Guid playerProfileId = Guid.CreateVersion7();
        Order order = NewOrder(customer.ProfileId, unitPrice: 100, playerProfileId: playerProfileId);
        await orders.PlaceAsync(order, Payment(order, customer, 100), null, Ct);

        order.Accept(Now);
        await orders.SaveTransitionAsync(order, OrderStatus.Pending, null, null, Ct);
        order.Finish(OrderOutcome.Delivered, Now, ConfirmWindow);
        await orders.SaveTransitionAsync(order, OrderStatus.Active, null, null, Ct);
        order.Confirm(Now.AddHours(1));
        Account earnings = await wallets.GetOrOpenAccountAsync(playerProfileId, AccountKind.PlayerEarnings, Ct);
        LedgerTransaction payout = LedgerTransaction.OrderPayout(
            order.Id, order.ServiceName, await orders.GetEscrowFundingAsync(order.Id, Ct), order.Fee, earnings, Now);

        Assert.Equal(OrderWriteOutcome.Saved, await orders.SaveTransitionAsync(order, OrderStatus.Finished, payout, null, Ct));
        Assert.Equal(90, await BalanceAsync(wallets, playerProfileId, AccountKind.PlayerEarnings));
        Assert.True((await orders.GetAsync(order.Id, Ct))!.UnlocksReview);
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task Refund_extends_bonus_grants_that_would_expire_too_soon()
    {
        (WalletRepository wallets, OrderRepository orders) = this.CreateRepositories();
        Customer customer = await CustomerWithBonusAsync(wallets, 40, lifetime: TimeSpan.FromHours(5));
        Order order = NewOrder(customer.ProfileId, unitPrice: 40);
        await orders.PlaceAsync(order, Payment(order, customer, 40), null, Ct);

        DateTimeOffset later = Now.AddHours(48);
        order.ExpireUnaccepted(later);
        LedgerTransaction refund = LedgerTransaction.OrderRefund(
            order.Id, order.ServiceName, await orders.GetEscrowFundingAsync(order.Id, Ct), customer.Paid, customer.Bonus, later);
        await orders.SaveTransitionAsync(order, OrderStatus.Pending, refund, later.AddDays(7), Ct);

        BonusGrant grant = Assert.Single(await wallets.GetActiveGrantsAsync(customer.ProfileId, later, Ct));
        Assert.Equal(40, grant.Remaining.Amount);
        Assert.Equal(later.AddDays(7), grant.ExpiresAt);
    }

    [Fact]
    public async Task Finds_due_and_disputed_orders_and_lists_each_side_newest_first()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        Guid customerId = Guid.CreateVersion7();
        Guid playerId = Guid.CreateVersion7();

        Order pending = NewOrder(customerId, 0, playerProfileId: playerId, at: Now);
        Order finished = NewOrder(customerId, 0, playerProfileId: playerId, at: Now.AddMinutes(1));
        Order disputed = NewOrder(customerId, 0, playerProfileId: playerId, at: Now.AddMinutes(2));
        foreach (Order o in new[] { pending, finished, disputed })
        {
            await orders.PlaceAsync(o, null, null, Ct);
        }

        finished.Accept(Now);
        await orders.SaveTransitionAsync(finished, OrderStatus.Pending, null, null, Ct);
        finished.Finish(OrderOutcome.Delivered, Now, ConfirmWindow);
        await orders.SaveTransitionAsync(finished, OrderStatus.Active, null, null, Ct);
        disputed.Accept(Now);
        await orders.SaveTransitionAsync(disputed, OrderStatus.Pending, null, null, Ct);
        disputed.Report("Nepřipojil se.", Now);
        await orders.SaveTransitionAsync(disputed, OrderStatus.Active, null, null, Ct);

        Assert.Empty(await orders.GetDueAsync(Now.AddHours(47), 10, Ct));
        Assert.Equal([pending.Id], (await orders.GetDueAsync(Now + AcceptWindow, 10, Ct)).Select(o => o.Id));
        Assert.Equal(
            [pending.Id, finished.Id],
            (await orders.GetDueAsync(Now + ConfirmWindow, 10, Ct)).Select(o => o.Id));
        Assert.Equal([disputed.Id], (await orders.GetDisputedAsync(Ct)).Select(o => o.Id));

        Assert.Equal(
            [disputed.Id, finished.Id],
            (await orders.ListForCustomerAsync(customerId, 0, 2, Ct)).Items.Select(o => o.Id));
        Assert.Equal(3, (await orders.ListForPlayerAsync(playerId, 0, 1, Ct)).TotalCount);
    }

    [Fact]
    public async Task Knows_whether_a_customer_has_a_completed_delivered_order_with_a_player()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        Guid customerId = Guid.CreateVersion7();
        Guid playerId = Guid.CreateVersion7();

        Order noShow = NewOrder(customerId, 0, playerProfileId: playerId);
        await orders.PlaceAsync(noShow, null, null, Ct);
        noShow.Accept(Now);
        await orders.SaveTransitionAsync(noShow, OrderStatus.Pending, null, null, Ct);
        noShow.Finish(OrderOutcome.CustomerNoShow, Now, ConfirmWindow);
        await orders.SaveTransitionAsync(noShow, OrderStatus.Active, null, null, Ct);
        noShow.Confirm(Now);
        await orders.SaveTransitionAsync(noShow, OrderStatus.Finished, null, null, Ct);
        Assert.False(await orders.HasReviewableOrderAsync(customerId, playerId, Ct));

        Order delivered = NewOrder(customerId, 0, playerProfileId: playerId);
        await orders.PlaceAsync(delivered, null, null, Ct);
        delivered.Accept(Now);
        await orders.SaveTransitionAsync(delivered, OrderStatus.Pending, null, null, Ct);
        delivered.Finish(OrderOutcome.Delivered, Now, ConfirmWindow);
        await orders.SaveTransitionAsync(delivered, OrderStatus.Active, null, null, Ct);
        Assert.False(await orders.HasReviewableOrderAsync(customerId, playerId, Ct)); // not confirmed yet
        Assert.Empty(await orders.GetPlayerStatsAsync([playerId], Now, Ct));

        delivered.Confirm(Now);
        await orders.SaveTransitionAsync(delivered, OrderStatus.Finished, null, null, Ct);
        Assert.True(await orders.HasReviewableOrderAsync(customerId, playerId, Ct));
        Assert.False(await orders.HasReviewableOrderAsync(Guid.CreateVersion7(), playerId, Ct));

        // The no-show does not count: nothing was provided.
        Assert.Equal(
            new Dictionary<Guid, PlayerOrderStats> { [playerId] = new(1, 1, 0, 1, 1) },
            await orders.GetPlayerStatsAsync([playerId, Guid.CreateVersion7()], Now, Ct));
    }

    [Fact]
    public async Task Player_stats_know_returning_customers_recent_orders_and_the_streak()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        Guid playerId = Guid.CreateVersion7();
        Guid regular = Guid.CreateVersion7();
        Guid once = Guid.CreateVersion7();

        await DeliverAsync(regular, Now.AddDays(-20));
        await CancelAsync(o => o.ExpireUnaccepted(Now.AddDays(-10) + AcceptWindow), Now.AddDays(-10)); // left unanswered: breaks the streak
        await DeliverAsync(regular, Now.AddDays(-7));
        await CancelAsync(o => o.Decline(Now.AddDays(-2)), Now.AddDays(-2)); // declined in time: does not
        await DeliverAsync(once, Now.AddDays(-1));

        Assert.Equal(
            new PlayerOrderStats(Completed: 3, Customers: 2, ReturningCustomers: 1, Recent: 2, Streak: 2),
            (await orders.GetPlayerStatsAsync([playerId], Now.AddDays(-7), Ct))[playerId]);

        async Task DeliverAsync(Guid customerId, DateTimeOffset at)
        {
            Order order = NewOrder(customerId, 0, playerProfileId: playerId, at: at);
            await orders.PlaceAsync(order, null, null, Ct);
            order.Accept(at);
            await orders.SaveTransitionAsync(order, OrderStatus.Pending, null, null, Ct);
            order.Finish(OrderOutcome.Delivered, at, ConfirmWindow);
            await orders.SaveTransitionAsync(order, OrderStatus.Active, null, null, Ct);
            order.Confirm(at);
            await orders.SaveTransitionAsync(order, OrderStatus.Finished, null, null, Ct);
        }

        async Task CancelAsync(Action<Order> cancel, DateTimeOffset at)
        {
            Order order = NewOrder(once, 0, playerProfileId: playerId, at: at);
            await orders.PlaceAsync(order, null, null, Ct);
            cancel(order);
            await orders.SaveTransitionAsync(order, OrderStatus.Pending, null, null, Ct);
        }
    }

    [Fact]
    public async Task Bonus_only_order_unlocks_no_recommendation_and_no_badge()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        Guid customerId = Guid.CreateVersion7();
        Guid playerId = Guid.CreateVersion7();
        Order order = Order.Place(
            customerId, playerId, Guid.CreateVersion7(), "Duo", null, 0, 1, 10, Now, AcceptWindow, isBonusOnly: true);
        await orders.PlaceAsync(order, null, null, Ct);
        order.Accept(Now);
        await orders.SaveTransitionAsync(order, OrderStatus.Pending, null, null, Ct);
        order.Finish(OrderOutcome.Delivered, Now, ConfirmWindow);
        await orders.SaveTransitionAsync(order, OrderStatus.Active, null, null, Ct);
        order.Confirm(Now);
        await orders.SaveTransitionAsync(order, OrderStatus.Finished, null, null, Ct);

        Assert.True((await orders.GetAsync(order.Id, Ct))!.IsBonusOnly);
        Assert.False(await orders.HasReviewableOrderAsync(customerId, playerId, Ct));
        Assert.Empty(await orders.GetPlayerStatsAsync([playerId], Now, Ct));
    }

    [Fact]
    public async Task Finds_open_orders_of_a_profile_on_either_side()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        Guid me = Guid.CreateVersion7();
        Order pending = NewOrder(me, 0);
        Order active = NewOrder(Guid.CreateVersion7(), 0, playerProfileId: me);
        Order finished = NewOrder(me, 0);
        Order foreign = NewOrder(Guid.CreateVersion7(), 0);
        foreach (Order o in new[] { pending, active, finished, foreign })
        {
            await orders.PlaceAsync(o, null, null, Ct);
        }

        active.Accept(Now);
        await orders.SaveTransitionAsync(active, OrderStatus.Pending, null, null, Ct);
        finished.Accept(Now);
        await orders.SaveTransitionAsync(finished, OrderStatus.Pending, null, null, Ct);
        finished.Finish(OrderOutcome.Delivered, Now, ConfirmWindow);
        await orders.SaveTransitionAsync(finished, OrderStatus.Active, null, null, Ct);

        Assert.Equal(
            new[] { pending.Id, active.Id }.Order(),
            (await orders.GetOpenAsync([me], Ct)).Select(o => o.Id).Order());
    }

    [Fact]
    public async Task Finds_unsettled_orders_on_either_side()
    {
        (_, OrderRepository orders) = this.CreateRepositories();
        Guid me = Guid.CreateVersion7();
        Order active = NewOrder(Guid.CreateVersion7(), 0, playerProfileId: me);
        Order finished = NewOrder(Guid.CreateVersion7(), 0, playerProfileId: me);
        Order disputed = NewOrder(Guid.CreateVersion7(), 0, playerProfileId: me);
        Order bought = NewOrder(me, 0);
        Order foreign = NewOrder(Guid.CreateVersion7(), 0);
        foreach (Order o in new[] { active, finished, disputed, bought, foreign })
        {
            await orders.PlaceAsync(o, null, null, Ct);
            o.Accept(Now);
            await orders.SaveTransitionAsync(o, OrderStatus.Pending, null, null, Ct);
        }

        foreach (Order o in new[] { finished, disputed, bought, foreign })
        {
            o.Finish(OrderOutcome.Delivered, Now, ConfirmWindow);
            await orders.SaveTransitionAsync(o, OrderStatus.Active, null, null, Ct);
        }

        disputed.Report("Nic neproběhlo.", Now);
        await orders.SaveTransitionAsync(disputed, OrderStatus.Finished, null, null, Ct);

        Assert.Equal(
            new[] { finished.Id, disputed.Id, bought.Id }.Order(),
            (await orders.GetUnsettledAsync([me], Ct)).Select(o => o.Id).Order());
    }

    [Fact]
    public async Task Concurrent_orders_never_spend_the_same_goins_twice()
    {
        (WalletRepository wallets, OrderRepository orders) = this.CreateRepositories();
        Customer customer = await CustomerWithBonusAsync(wallets, 50);
        Order[] placed = [.. Enumerable.Range(0, 6).Select(_ => NewOrder(customer.ProfileId, unitPrice: 50))];

        // Every order was prepared from the same wallet snapshot (50 Goins), as concurrent requests would be.
        OrderWriteOutcome[] outcomes = await Task.WhenAll(
            placed.Select(o => Task.Run(() => orders.PlaceAsync(o, Payment(o, customer, 50), null, Ct), Ct)));

        Assert.Equal(1, outcomes.Count(o => o == OrderWriteOutcome.Saved));
        Assert.All(outcomes.Where(o => o != OrderWriteOutcome.Saved), o => Assert.Equal(OrderWriteOutcome.InsufficientFunds, o));
        Assert.Equal(0, await BalanceAsync(wallets, customer.ProfileId, AccountKind.CustomerBonus));
        Assert.Equal(1, (await orders.ListForCustomerAsync(customer.ProfileId, 0, 10, Ct)).TotalCount);
        await this.AssertLedgerConsistentAsync();
    }

    [Fact]
    public async Task Concurrent_dispute_resolutions_move_the_escrow_only_once()
    {
        (WalletRepository wallets, OrderRepository orders) = this.CreateRepositories();
        Customer customer = await CustomerWithBonusAsync(wallets, 100);
        Guid playerProfileId = Guid.CreateVersion7();
        Order order = NewOrder(customer.ProfileId, unitPrice: 100, playerProfileId: playerProfileId);
        await orders.PlaceAsync(order, Payment(order, customer, 100), null, Ct);
        order.Accept(Now);
        await orders.SaveTransitionAsync(order, OrderStatus.Pending, null, null, Ct);
        order.Report("Nepřipojil se.", Now);
        await orders.SaveTransitionAsync(order, OrderStatus.Active, null, null, Ct);

        // Two admins (or one double click) decide the same dispute at once, one each way.
        EscrowFunding funding = await orders.GetEscrowFundingAsync(order.Id, Ct);
        Account earnings = await wallets.GetOrOpenAccountAsync(playerProfileId, AccountKind.PlayerEarnings, Ct);
        Order forPlayer = (await orders.GetAsync(order.Id, Ct))!;
        forPlayer.ResolveForPlayer(Guid.CreateVersion7(), Now);
        Order forCustomer = (await orders.GetAsync(order.Id, Ct))!;
        forCustomer.ResolveForCustomer(Guid.CreateVersion7(), Now);
        LedgerTransaction payout = LedgerTransaction.OrderPayout(
            order.Id, order.ServiceName, funding, order.Fee, earnings, Now);
        LedgerTransaction refund = LedgerTransaction.OrderRefund(
            order.Id, order.ServiceName, funding, customer.Paid, customer.Bonus, Now);

        OrderWriteOutcome[] outcomes = await Task.WhenAll(
            Task.Run(() => orders.SaveTransitionAsync(forPlayer, OrderStatus.Disputed, payout, null, Ct), Ct),
            Task.Run(() => orders.SaveTransitionAsync(forCustomer, OrderStatus.Disputed, refund, null, Ct), Ct));

        Assert.Equal(1, outcomes.Count(o => o == OrderWriteOutcome.Saved));
        Assert.Equal(1, outcomes.Count(o => o == OrderWriteOutcome.StateChanged));
        long paidToPlayer = await BalanceAsync(wallets, playerProfileId, AccountKind.PlayerEarnings);
        long refunded = await BalanceAsync(wallets, customer.ProfileId, AccountKind.CustomerBonus);
        Assert.True(
            (paidToPlayer == 90 && refunded == 0) || (paidToPlayer == 0 && refunded == 100),
            $"Escrow moved more than once: player {paidToPlayer}, customer {refunded}.");
        await this.AssertLedgerConsistentAsync();
    }

    private static Order NewOrder(
        Guid customerProfileId,
        long unitPrice,
        int quantity = 1,
        Guid? playerProfileId = null,
        DateTimeOffset? at = null) => Order.Place(
        customerProfileId,
        playerProfileId ?? Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        "Valorant duo",
        "/ hodina",
        unitPrice,
        quantity,
        10,
        at ?? Now,
        AcceptWindow);

    private static LedgerTransaction Payment(Order order, Customer customer, long bonus) => LedgerTransaction.OrderPayment(
        order.Id,
        order.ServiceName,
        new EscrowFunding(0, [new BonusPart(customer.Grant.Id, bonus)]),
        customer.Paid,
        customer.Bonus,
        Now);

    private static async Task<long> BalanceAsync(WalletRepository wallets, Guid profileId, AccountKind kind) =>
        (await wallets.GetAccountsAsync(profileId, Ct)).SingleOrDefault(a => a.Kind == kind)?.Balance ?? 0;

    private static async Task<Customer> CustomerWithBonusAsync(WalletRepository wallets, long amount, TimeSpan? lifetime = null)
    {
        Guid profileId = Guid.CreateVersion7();
        Account paid = await wallets.GetOrOpenAccountAsync(profileId, AccountKind.CustomerPaid, Ct);
        Account bonus = await wallets.GetOrOpenAccountAsync(profileId, AccountKind.CustomerBonus, Ct);
        BonusGrant grant = BonusGrant.Create(profileId, new Goin(amount), "Bonus", Now, lifetime ?? BonusGrant.DefaultLifetime);
        Assert.Equal(
            PostOutcome.Posted,
            await wallets.PostAsync(LedgerTransaction.Reward(grant, bonus, $"test:{grant.Id}"), grant, Ct));
        return new Customer(profileId, paid, bonus, grant);
    }

    private static OrderMessage Message(Order order, OrderRole from, string text) =>
        new(Guid.CreateVersion7(), order.Id, from, text, Now);

    private (WalletRepository Wallets, OrderRepository Orders) CreateRepositories()
    {
        Assert.SkipWhen(this.factory is null, $"Set {ConnectionVariable} to run the PostgreSQL order tests.");
        return (new WalletRepository(this.factory!, TimeProvider.System), new OrderRepository(this.factory!));
    }

    /// <summary>
    ///     Every stored balance equals the sum of its entries, and every bonus account equals its grants' remaining sum.
    /// </summary>
    private async Task AssertLedgerConsistentAsync()
    {
        await using WalletsContext context = this.factory!.CreateDbContext();
        var balances = await context.Accounts
            .Select(a => new
            {
                a.Kind,
                a.Balance,
                Sum = context.Entries.Where(e => e.AccountId == a.Id).Sum(e => (long?)e.Amount) ?? 0,
                Grants = context.BonusGrants.Where(g => g.CustomerProfileId == a.OwnerProfileId).Sum(g => (long?)g.Remaining) ?? 0,
            })
            .ToListAsync(Ct);

        Assert.All(balances, b => Assert.Equal(b.Sum, b.Balance));
        Assert.All(balances.Where(b => b.Kind == AccountKind.CustomerBonus), b => Assert.Equal(b.Grants, b.Balance));
    }

    private sealed record Customer(Guid ProfileId, Account Paid, Account Bonus, BonusGrant Grant);

    private sealed class TestContextFactory : IDbContextFactory<WalletsContext>
    {
        private readonly DbContextOptions<WalletsContext> options;

        public TestContextFactory(string connection)
        {
            this.options = new DbContextOptionsBuilder<WalletsContext>()
                .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "wallets"))
                .Options;
        }

        public WalletsContext CreateDbContext() => new(this.options);
    }
}
