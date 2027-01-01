using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging.Abstractions;

using Xunit;

using Zagejmi.Application.Auth.Users.DeleteUser;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Orders.Messages;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Images;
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
        s.World.Pictures.Failure = new IOException("The storage is away.");

        Assert.True((await s.Delete(forfeit: false)).IsSuccess);

        // The row still says where the file is.
        Assert.Single(s.World.Pictures.Rows);
    }

    [Fact]
    public async Task Replaced_pictures_go_away_unless_somebody_else_shows_them()
    {
        Setup s = new();
        s.World.Pictures.Add(s.Customer.Id);
        Guid shared = s.World.Pictures.Add(s.Customer.Id);
        Guid foreign = s.World.Pictures.Add();
        s.World.ProfileEraser.Used.Add(shared);

        Assert.True((await s.Delete(forfeit: false)).IsSuccess);

        Assert.Equal(new[] { shared, foreign }.Order(), s.World.Pictures.Rows.Keys.Order());
    }

    [Fact]
    public async Task Job_deletes_pictures_left_by_an_outage()
    {
        Setup s = new();
        s.World.Pictures.Add(s.Customer.Id);
        s.World.Pictures.Failure = new IOException("The storage is away.");
        Assert.True((await s.Delete(forfeit: false)).IsSuccess);
        Assert.Single(s.World.Pictures.Rows);

        s.World.Pictures.Failure = null;
        await s.Job.Handle(Ct);

        Assert.Empty(s.World.Pictures.Rows);
        Assert.Empty(s.World.Pictures.Files);
    }

    [Fact]
    public async Task Storage_that_does_not_answer_does_not_stop_the_job()
    {
        Setup s = new();
        s.World.ProfileEraser.Left[s.User.Id] = [s.World.Pictures.Add()];
        s.World.Users.Items.Remove(s.User);
        s.AgeProfiles(TimeSpan.FromDays(1));
        s.World.Pictures.Failure = new TaskCanceledException();

        Assert.Equal(1, await s.Job.Handle(Ct));

        Assert.Single(s.World.Pictures.Rows);
    }

    [Fact]
    public async Task Stopping_the_job_never_leaves_a_row_without_its_file()
    {
        Setup s = new();
        s.World.ProfileEraser.Left[s.User.Id] = [s.World.Pictures.Add(s.Customer.Id), s.World.Pictures.Add(s.Customer.Id)];
        s.World.Users.Items.Remove(s.User);
        s.AgeProfiles(TimeSpan.FromDays(1));
        using CancellationTokenSource stopping = new();
        s.World.Pictures.FileDeleted = stopping.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.Job.Handle(stopping.Token));

        ImageBlob left = Assert.Single(s.World.Pictures.Rows.Values);
        Assert.Equal([left.BlobKey], s.World.Pictures.Files);

        s.World.Pictures.FileDeleted = null;
        await s.Job.Handle(Ct);
        Assert.Empty(s.World.Pictures.Rows);
    }

    [Fact]
    public async Task Closing_the_page_does_not_stop_a_started_deletion()
    {
        Setup s = new();
        s.World.AddOrder(s.Customer.Id, Guid.CreateVersion7(), complete: false);
        using CancellationTokenSource page = new();
        s.World.Users.BeforeRemove = page.CancelAsync;

        Assert.True((await s.Delete(forfeit: false, cancellationToken: page.Token)).IsSuccess);

        Assert.DoesNotContain(s.User, s.World.Users.Items);
        Assert.Single(s.World.Email.Sent);
    }

    [Fact]
    public async Task Failed_erasing_does_not_fail_the_deletion()
    {
        Setup s = new();
        s.World.ProfileEraser.Failing.Add(s.User.Id);

        Assert.True((await s.Delete(forfeit: false)).IsSuccess);
        Assert.DoesNotContain(s.User, s.World.Users.Items);
    }

    [Fact]
    public async Task Job_finishes_an_interrupted_deletion()
    {
        Setup s = new();
        Guid picture = s.World.Pictures.Add();
        s.World.ProfileEraser.Left[s.User.Id] = [picture];
        s.World.Users.Items.Remove(s.User);
        s.AgeProfiles(TimeSpan.FromMinutes(61));

        Assert.Equal(1, await s.Job.Handle(Ct));

        Assert.Equal([s.User.Id], s.World.ProfileEraser.Erased);
        Assert.Empty(s.World.Pictures.Rows);
        Assert.Equal(0, await s.Job.Handle(Ct));
    }

    [Fact]
    public async Task Job_leaves_a_registration_in_progress_alone()
    {
        Setup s = new();
        s.World.Users.Items.Remove(s.User);
        s.AgeProfiles(TimeSpan.FromMinutes(59));

        Assert.Equal(0, await s.Job.Handle(Ct));
        Assert.Empty(s.World.ProfileEraser.Erased);
    }

    [Fact]
    public async Task One_failing_account_does_not_stop_the_others()
    {
        Setup s = new();
        User other = s.World.AddUser("petr", verified: true).User;
        s.World.Users.Items.Clear();
        s.World.ProfileEraser.Failing.Add(s.User.Id);
        s.AgeProfiles(TimeSpan.FromDays(1));

        Assert.Equal(1, await s.Job.Handle(Ct));
        Assert.Equal([other.Id], s.World.ProfileEraser.Erased);
    }

    [Fact]
    public async Task Messages_go_away_once_the_order_is_closed()
    {
        Setup s = new();
        Guid playerId = Guid.CreateVersion7();
        Order order = s.World.AddOrder(s.Customer.Id, playerId, complete: false);
        order.Report("Nic neproběhlo.", s.Now);
        s.World.Orders.Stored[order.Id] = order.ToSnapshot();
        OrderMessage own = new(Guid.CreateVersion7(), order.Id, OrderRole.Customer, "Ahoj", s.Now);
        OrderMessage answer = own with { Id = Guid.CreateVersion7(), From = OrderRole.Player };
        s.World.Orders.Messages.AddRange([own, answer]);
        Assert.True((await s.Delete(forfeit: false)).IsSuccess);

        await s.Job.Handle(Ct);
        Assert.Equal(2, s.World.Orders.Messages.Count);

        order.ResolveForCustomer(Guid.CreateVersion7(), s.Now);
        s.World.Orders.Stored[order.Id] = order.ToSnapshot();
        await s.Job.Handle(Ct);
        Assert.Equal([answer], s.World.Orders.Messages);
    }

    [Fact]
    public async Task Deleted_user_gets_an_email()
    {
        Setup s = new();

        Assert.Equal("User.InvalidPassword", (await s.Delete(forfeit: false, password: "spatne")).Error?.Code);
        Assert.Empty(s.World.Email.Sent);

        Assert.True((await s.Delete(forfeit: false)).IsSuccess);
        (string to, string subject, _) = Assert.Single(s.World.Email.Sent);
        Assert.Equal(("jana@example.test", "Účet je smazaný"), (to, subject));
    }

    [Fact]
    public async Task Failing_email_does_not_undo_the_deletion()
    {
        Setup s = new();
        s.World.Email.Fail = true;

        Assert.True((await s.Delete(forfeit: false)).IsSuccess);
        Assert.DoesNotContain(s.User, s.World.Users.Items);
        Assert.Equal([s.User.Id], s.World.ProfileEraser.Erased);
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

        public EraseAbandonedAccountsHandler Job => new(
            this.World.ProfileEraser,
            this.World.Eraser(),
            this.World.Orders,
            this.World.Clock,
            NullLogger<EraseAbandonedAccountsHandler>.Instance);

        public DateTimeOffset Now => this.World.Clock.GetUtcNow();

        /// <summary>
        ///     Makes every customer profile this old; profiles take their creation time from the real clock.
        /// </summary>
        public void AgeProfiles(TimeSpan age)
        {
            CustomerProfile[] aged =
            [
                .. this.World.Profiles.Customers.Select(c => new CustomerProfile(c.Id, c.UserId, c.DisplayName) { CreatedAt = this.Now - age }),
            ];
            this.World.Profiles.Customers.Clear();
            this.World.Profiles.Customers.AddRange(aged);
        }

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

        public Task<Result> Delete(bool forfeit, string password = "heslo123", CancellationToken? cancellationToken = null) =>
            this.World.DeleteUser()
                .Handle(new DeleteUserCommand { Id = this.User.Id, Password = password, ForfeitGoins = forfeit }, cancellationToken ?? Ct);
    }
}
