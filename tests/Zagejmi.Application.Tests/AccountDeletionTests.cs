using System;
using System.Threading;
using System.Threading.Tasks;

using Xunit;

using Zagejmi.Application.Auth.Users.DeleteUser;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Orders;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

/// <summary>
///     What a user is told before deleting their account, and what they have to confirm.
/// </summary>
public sealed class AccountDeletionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Customer_with_paid_goins_has_to_confirm()
    {
        Setup s = new();
        await s.BuyAsync(250);

        ErrorDetail error = (await s.Delete(forfeit: false)).Error!;
        Assert.Equal("User.LosesGoins", error.Code);
        Assert.Contains("250", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Výdělek", error.Message, StringComparison.Ordinal);
        Assert.Contains(s.User, s.World.Users.Items);

        Assert.True((await s.Delete(forfeit: true)).IsSuccess);
        Assert.DoesNotContain(s.User, s.World.Users.Items);
    }

    [Fact]
    public async Task Refund_of_an_open_order_counts_as_lost()
    {
        Setup s = new();
        await s.BuyAsync(200);
        await s.PayOrderAsync(50);

        AccountDeletionSummary summary = await s.Summary();

        Assert.Equal(new AccountDeletionSummary(1, 200, 0, 0, 0, false), summary);
    }

    [Fact]
    public async Task Bonus_alone_needs_no_confirmation()
    {
        Setup s = new();
        await s.GiveBonusAsync(50);

        AccountDeletionSummary summary = await s.Summary();

        Assert.Equal(50, summary.BonusGoins);
        Assert.False(summary.LosesGoins);
        Assert.True((await s.Delete(forfeit: false)).IsSuccess);
    }

    [Fact]
    public async Task Open_top_up_and_disputed_order_count_as_pending()
    {
        Setup s = new();
        await s.World.TopUps.AddAsync(
            new TopUp { Id = Guid.CreateVersion7(), CustomerProfileId = s.Customer.Id, Goins = 100, CreatedAt = s.Now },
            Ct);
        await s.BuyAsync(50);
        await s.PayOrderAsync(50, disputed: true);

        AccountDeletionSummary summary = await s.Summary();

        Assert.Equal(new AccountDeletionSummary(0, 0, 0, 0, 150, false), summary);
        Assert.Equal("User.LosesGoins", (await s.Delete(forfeit: false)).Error?.Code);
    }

    [Fact]
    public async Task Summary_of_an_unknown_user_is_not_found()
    {
        Setup s = new();

        Result<AccountDeletionSummary> result = await new GetAccountDeletionHandler(s.World.Users, s.World.DeletionCheck())
            .Handle(Guid.CreateVersion7(), Ct);

        Assert.Equal(ErrorType.NotFound, result.Error?.Type);
    }

    [Fact]
    public async Task Deleting_erases_the_profiles_and_their_pictures()
    {
        Setup s = new();
        Guid picture = s.World.Pictures.Add();
        Guid foreign = s.World.Pictures.Add();
        s.World.ProfileEraser.Left[s.User.Id] = [picture];

        Assert.True((await s.Delete(forfeit: false)).IsSuccess);

        Assert.Equal([s.User.Id], s.World.ProfileEraser.Erased);
        Assert.Equal([foreign], s.World.Pictures.Rows.Keys);
        Assert.Single(s.World.Pictures.Files);
    }

    [Fact]
    public async Task Storage_outage_does_not_stop_the_deletion()
    {
        Setup s = new();
        s.World.ProfileEraser.Left[s.User.Id] = [s.World.Pictures.Add()];
        s.World.Pictures.Fail = true;

        Assert.True((await s.Delete(forfeit: false)).IsSuccess);

        // The row still says where the file is.
        Assert.Single(s.World.Pictures.Rows);
    }

    [Fact]
    public async Task Failed_erasing_does_not_fail_the_deletion()
    {
        Setup s = new();
        s.World.ProfileEraser.Failing.Add(s.User.Id);

        Assert.True((await s.Delete(forfeit: false)).IsSuccess);
        Assert.DoesNotContain(s.User, s.World.Users.Items);
    }

    private sealed class Setup
    {
        public Setup()
        {
            (this.User, this.Customer) = this.World.AddUser("jana", verified: true);
        }

        public TestWorld World { get; } = new();

        public User User { get; }

        public CustomerProfile Customer { get; }

        public DateTimeOffset Now => this.World.Clock.GetUtcNow();

        public async Task BuyAsync(long goins)
        {
            Account paid = await this.World.Wallets.GetOrOpenAccountAsync(this.Customer.Id, AccountKind.CustomerPaid, Ct);
            await this.World.Wallets.PostAsync(LedgerTransaction.TopUp(Guid.CreateVersion7(), goins, paid, this.Now), null, Ct);
        }

        public async Task GiveBonusAsync(long goins)
        {
            Account bonus = await this.World.Wallets.GetOrOpenAccountAsync(this.Customer.Id, AccountKind.CustomerBonus, Ct);
            BonusGrant grant = BonusGrant.Create(this.Customer.Id, new Goin(goins), "Bonus", this.Now, BonusGrant.DefaultLifetime);
            await this.World.Wallets.PostAsync(LedgerTransaction.Reward(grant, bonus, $"test:{grant.Id}"), grant, Ct);
        }

        /// <summary>
        ///     The customer pays an order with bought Goins; it waits for the player, or for an admin when disputed.
        /// </summary>
        public async Task PayOrderAsync(long price, bool disputed = false)
        {
            Account paid = await this.World.Wallets.GetOrOpenAccountAsync(this.Customer.Id, AccountKind.CustomerPaid, Ct);
            Account bonus = await this.World.Wallets.GetOrOpenAccountAsync(this.Customer.Id, AccountKind.CustomerBonus, Ct);
            Order order = Order.Place(
                this.Customer.Id, Guid.CreateVersion7(), Guid.CreateVersion7(), "Duo", null, price, 1, 10, this.Now, TimeSpan.FromHours(48));
            if (disputed)
            {
                order.Accept(this.Now);
                order.Finish(OrderOutcome.Delivered, this.Now, TimeSpan.FromHours(72));
                order.Report("Nic neproběhlo.", this.Now);
            }

            LedgerTransaction payment = LedgerTransaction.OrderPayment(
                order.Id, "Duo", new EscrowFunding(price, []), paid, bonus, this.Now);
            Assert.Equal(OrderWriteOutcome.Saved, await this.World.Orders.PlaceAsync(order, payment, null, Ct));
        }

        public async Task<AccountDeletionSummary> Summary() =>
            (await new GetAccountDeletionHandler(this.World.Users, this.World.DeletionCheck()).Handle(this.User.Id, Ct)).Value;

        public Task<Result> Delete(bool forfeit) =>
            this.World.DeleteUser()
                .Handle(new DeleteUserCommand { Id = this.User.Id, Password = "heslo123", ForfeitGoins = forfeit }, Ct);
    }
}
