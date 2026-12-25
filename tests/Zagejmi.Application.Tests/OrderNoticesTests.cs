using System;
using System.Linq;

using Xunit;

using Zagejmi.Application.Orders.Notices;
using Zagejmi.Domain.Orders;

namespace Zagejmi.Application.Tests;

public sealed class OrderNoticesTests
{
    private const OrderNoticeRecipient Customer = OrderNoticeRecipient.Customer;
    private const OrderNoticeRecipient Player = OrderNoticeRecipient.Player;

    private static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Now.AddHours(1);

    [Fact]
    public void New_order_goes_to_the_player_now_and_again_12_hours_before_the_deadline()
    {
        Assert.Equal(
            [
                new OrderNotice(OrderNoticeKind.Placed, Player, Now),
                new OrderNotice(OrderNoticeKind.AcceptReminder, Player, Now.AddHours(36)),
            ],
            OrderNotices.For(NewOrder()));
    }

    [Fact]
    public void Short_accept_window_has_no_reminder()
    {
        Assert.Equal([OrderNoticeKind.Placed], OrderNotices.For(NewOrder(TimeSpan.FromHours(12))).Select(n => n.Kind));
    }

    [Fact]
    public void Every_change_goes_to_the_side_waiting_for_it()
    {
        Assert.Equal([(OrderNoticeKind.Accepted, Customer)], After(o => o.Accept(Later)));
        Assert.Equal([(OrderNoticeKind.Cancelled, Customer)], After(o => o.Decline(Later)));
        Assert.Equal([(OrderNoticeKind.Cancelled, Customer)], After(o => o.ExpireUnaccepted(Now.AddHours(48))));
        Assert.Equal([(OrderNoticeKind.Cancelled, Player)], After(o => o.CancelByCustomer(Later)));
        Assert.Equal([(OrderNoticeKind.Finished, Customer)], After(Finish));
        Assert.Equal(
            [(OrderNoticeKind.Completed, Player)],
            After(o =>
            {
                Finish(o);
                o.Confirm(Later);
            }));
        Assert.Equal([(OrderNoticeKind.Reported, Player), (OrderNoticeKind.Reported, OrderNoticeRecipient.Admin)], After(Report));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Admin_decision_goes_to_both_sides(bool forCustomer)
    {
        Assert.Equal(
            [(OrderNoticeKind.Resolved, Customer), (OrderNoticeKind.Resolved, Player)],
            After(o =>
            {
                Report(o);
                _ = forCustomer ? o.ResolveForCustomer(Guid.NewGuid(), Later) : o.ResolveForPlayer(Guid.NewGuid(), Later);
            }));
    }

    [Fact]
    public void Deleted_account_email_waits_until_the_deleted_side_has_no_address()
    {
        Order order = NewOrder();
        order.CancelForDeletedAccount(Later);

        Assert.All(OrderNotices.For(order), n => Assert.True(n.SendAfter > Later));
        Assert.Equal(2, OrderNotices.For(order).Count);
    }

    [Fact]
    public void Emails_asking_for_an_action_are_dropped_once_it_is_done()
    {
        Order order = NewOrder();
        Assert.True(OrderNotices.IsCurrent(OrderNoticeKind.AcceptReminder, order));

        order.Accept(Later);
        Assert.False(OrderNotices.IsCurrent(OrderNoticeKind.Placed, order));
        Assert.False(OrderNotices.IsCurrent(OrderNoticeKind.AcceptReminder, order));
        Assert.True(OrderNotices.IsCurrent(OrderNoticeKind.Accepted, order));
    }

    private static (OrderNoticeKind Kind, OrderNoticeRecipient Recipient)[] After(Action<Order> change)
    {
        Order order = NewOrder();
        change(order);
        return [.. OrderNotices.For(order).Select(n => (n.Kind, n.Recipient))];
    }

    private static void Finish(Order order)
    {
        order.Accept(Now);
        order.Finish(OrderOutcome.Delivered, Now, TimeSpan.FromHours(72));
    }

    private static void Report(Order order)
    {
        order.Accept(Now);
        order.Report("Nepřipojil se.", Later);
    }

    private static Order NewOrder(TimeSpan? acceptWindow = null) => Order.Place(
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Valorant duo", null, 50, 1, 10, Now, acceptWindow ?? TimeSpan.FromHours(48));
}
