using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Xunit;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Users.BanUser;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

/// <summary>
///     What an admin finds and sees before banning an account.
/// </summary>
public sealed class FindAccountsTests
{
    private readonly TestWorld world = new();
    private readonly AdminOptions adminOptions = new() { Emails = ["sprava@example.test"] };
    private readonly User admin;
    private readonly User jana;
    private readonly CustomerProfile customer;
    private readonly PlayerProfile player;

    public FindAccountsTests()
    {
        this.admin = this.world.AddUser("sprava", verified: true).User;
        (this.jana, this.customer) = this.world.AddUser("jana", verified: true);
        this.player = new PlayerProfile(Guid.CreateVersion7(), this.jana.Id, "Hráčka Jana");
        this.world.Profiles.Players.Add(this.player);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private BanRules Rules => this.world.BanRules(Options.Create(this.adminOptions));

    [Theory]
    [InlineData("jana")]
    [InlineData(" JANA ")]
    [InlineData("Jana@Example.test")]
    [InlineData("hráčka jana")]
    public async Task Finds_by_user_name_email_and_display_name(string text)
    {
        // The user name and the customer profile carry the same name; the account shows once.
        Assert.Equal(
            [new FoundAccount(this.jana.Id, "jana", "jana@example.test", false)],
            (await this.Find(text)).Value);
    }

    [Fact]
    public async Task One_name_can_belong_to_two_accounts()
    {
        User petr = this.world.AddUser("petr", verified: true).User;
        this.world.Profiles.Players.Add(new PlayerProfile(Guid.CreateVersion7(), petr.Id, "jana"));

        Assert.Equal([this.jana.Id, petr.Id], (await this.Find("jana")).Value.Select(a => a.UserId));
    }

    [Fact]
    public async Task Finds_a_deleted_account_by_its_link()
    {
        this.world.Users.Items.Remove(this.jana);

        foreach (string text in new[] { $"https://zagejmi.cz/players/{this.player.Id}?from=x", this.customer.Id.ToString() })
        {
            FoundAccount found = Assert.Single((await this.Find(text)).Value);
            Assert.Equal((this.jana.Id, true, null), (found.UserId, found.IsDeleted, found.Email));
            Assert.Equal($"Smazaný účet {this.jana.Id.ToString()[^8..]}", found.Name);
        }
    }

    [Theory]
    [InlineData("nikdo")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("01a2cef2-39ea-7e29-af53-f6be4f390c9b")]
    public async Task Unknown_text_finds_nothing(string? text)
    {
        Assert.Empty((await this.Find(text)).Value);
    }

    [Fact]
    public async Task Only_an_admin_searches()
    {
        Assert.Equal("Admin.Required", (await this.Find("jana", this.jana)).Error?.Code);
        Assert.Equal("Admin.Required", (await this.Preview(this.jana.Id, this.jana)).Error?.Code);
    }

    [Fact]
    public async Task Preview_shows_losses_and_reviews()
    {
        Account paid = await this.world.Wallets.GetOrOpenAccountAsync(this.customer.Id, AccountKind.CustomerPaid, Ct);
        await this.world.Wallets.PostAsync(LedgerTransaction.TopUp(Guid.CreateVersion7(), 250, paid, this.world.Clock.GetUtcNow()), null, Ct);
        this.world.ProfileEraser.Written[this.jana.Id] = 3;

        BanPreview preview = (await this.Preview(this.jana.Id)).Value;

        Assert.Equal("jana", preview.Account.Name);
        Assert.Equal((250, 3, true), (preview.Losses.PaidGoins, preview.WrittenReviews, preview.CanBlockEmail));
        Assert.Null(preview.Ban);
        Assert.Null(preview.Refusal);
    }

    [Fact]
    public async Task Preview_says_when_the_mailbox_is_unknown()
    {
        User petr = this.world.AddUser("petr", verified: false).User;
        Assert.False((await this.Preview(petr.Id)).Value.CanBlockEmail);

        this.world.Users.Items.Remove(this.jana);
        Assert.False((await this.Preview(this.jana.Id)).Value.CanBlockEmail);

        this.world.Users.SignUpBonusClaims["jana@example.test"] = this.jana.Id;
        Assert.True((await this.Preview(this.jana.Id)).Value.CanBlockEmail);
    }

    [Fact]
    public async Task Preview_of_a_banned_account_shows_the_ban()
    {
        AccountBan ban = new(this.jana.Id, this.admin.Id, "Podvod", this.world.Clock.GetUtcNow(), true);
        await this.world.Bans.TryBanAsync(ban, "jana@example.test", Ct);

        BanPreview preview = (await this.Preview(this.jana.Id)).Value;

        Assert.Equal(ban, preview.Ban);
        Assert.Equal("Ban.AlreadyBanned", preview.Refusal?.Code);
    }

    [Fact]
    public async Task Preview_explains_why_a_ban_is_not_possible()
    {
        Assert.Equal("Ban.Self", (await this.Preview(this.admin.Id)).Value.Refusal?.Code);
        Assert.Equal(ErrorType.NotFound, (await this.Preview(Guid.CreateVersion7())).Error?.Type);
    }

    private Task<Result<IReadOnlyList<FoundAccount>>> Find(string? text, User? by = null) =>
        new FindAccountsHandler(this.world.Users, this.world.Profiles, this.Rules)
            .Handle(new FindAccountsQuery((by ?? this.admin).Id, text), Ct);

    private Task<Result<BanPreview>> Preview(Guid userId, User? by = null) =>
        new GetBanPreviewHandler(this.world.Users, this.world.Bans, this.world.ProfileEraser, this.world.DeletionCheck(), this.Rules)
            .Handle(new GetBanPreviewQuery((by ?? this.admin).Id, userId), Ct);
}
