using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Xunit;

using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.Reviews;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Infrastructure.Auth.Users.Ctx;
using Zagejmi.Infrastructure.Auth.Users.Records;
using Zagejmi.Infrastructure.Profiles.Ctx;
using Zagejmi.Infrastructure.Profiles.Records;
using Zagejmi.Infrastructure.Profiles.Repositories;

namespace Zagejmi.Infrastructure.Tests.Profiles;

/// <summary>
///     Runs the erasing of deleted accounts against a real PostgreSQL (set ZAGEJMI_TEST_POSTGRES, see the
///     wallet tests); each run uses its own throw-away database.
/// </summary>
public sealed class ProfileEraserTests : IAsyncLifetime
{
    private const string ConnectionVariable = "ZAGEJMI_TEST_POSTGRES";

    private static readonly DateTimeOffset Start = new(2026, 11, 14, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string? serverConnection = Environment.GetEnvironmentVariable(ConnectionVariable);
    private readonly string databaseName = $"zagejmi_test_{Guid.NewGuid():N}";
    private TestContextFactory? factory;
    private DbContextOptions<ZagejmiUsersContext>? usersOptions;

    public async ValueTask InitializeAsync()
    {
        if (this.serverConnection is null)
        {
            return;
        }

        string connection = new NpgsqlConnectionStringBuilder(this.serverConnection) { Database = this.databaseName }
            .ConnectionString;

        // A profiles migration reads users.Users, so migrate in the same order as the app does.
        this.usersOptions = new DbContextOptionsBuilder<ZagejmiUsersContext>()
            .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "users"))
            .Options;
        await using (ZagejmiUsersContext users = new(this.usersOptions))
        {
            await users.Database.MigrateAsync(Ct);
        }

        this.factory = new TestContextFactory(connection);
        await using ProfilesContext context = this.factory.CreateDbContext();
        await context.Database.MigrateAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (this.factory is null)
        {
            return;
        }

        await using ProfilesContext context = this.factory.CreateDbContext();
        await context.Database.EnsureDeletedAsync(Ct);
    }

    [Fact]
    public async Task Erasing_removes_personal_data_and_keeps_the_rows()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        (CustomerProfile customer, PlayerProfile player) = await AddBothAsync(profiles, userId, "jana");
        (CustomerProfile friend, PlayerProfile friendPlayer) = await AddBothAsync(profiles, Guid.CreateVersion7(), "petr");
        await this.SubscribeAsync(customer.Id, friendPlayer.Id);
        await this.SubscribeAsync(friend.Id, player.Id);
        await this.AddServiceAsync(player.Id, null);
        await this.AddServiceAsync(friendPlayer.Id, null);

        await this.Eraser.EraseAsync(userId, Start, Ct);

        await using ProfilesContext context = this.factory!.CreateDbContext();
        CustomerProfileRecord erasedCustomer = await context.Customers.SingleAsync(c => c.Id == customer.Id, Ct);
        PlayerProfileRecord erasedPlayer = await context.Players.SingleAsync(p => p.Id == player.Id, Ct);
        Assert.Equal(customer.Id.ToString(), erasedCustomer.DisplayName);
        Assert.Equal(Start, erasedCustomer.ErasedAt);
        Assert.Equal(player.Id.ToString(), erasedPlayer.DisplayName);
        Assert.Null(erasedPlayer.Description);
        Assert.Equal(Start, erasedPlayer.ErasedAt);
        Assert.Equal(0, await context.Subscriptions.CountAsync(Ct));
        Assert.Equal(friendPlayer.Id, (await context.PlayerServices.SingleAsync(Ct)).PlayerProfileId);
        Assert.Equal("petr", (await context.Players.SingleAsync(p => p.Id == friendPlayer.Id, Ct)).DisplayName);

        IReadOnlyDictionary<Guid, ProfileCard> cards = await profiles.GetProfileCardsAsync([customer.Id, player.Id], Ct);
        Assert.All(cards.Values, c => Assert.Equal("Smazaný účet", c.DisplayName));
        Assert.Equal(2, cards.Count);
    }

    [Fact]
    public async Task Written_reviews_stay_without_a_name()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        (CustomerProfile author, _) = await AddBothAsync(profiles, userId, "jana");
        (_, PlayerProfile reviewed) = await AddBothAsync(profiles, Guid.CreateVersion7(), "petr");
        PlayerReviewRepository playerReviews = new(this.factory!);
        ServiceReviewRepository serviceReviews = new(this.factory!);
        await playerReviews.UpsertAsync(Recommendation(reviewed.Id, author.Id), Ct);
        await serviceReviews.UpsertAsync(Review(reviewed.Id, author.Id), Ct);

        await this.Eraser.EraseAsync(userId, Start, Ct);

        PlayerReviewItem recommendation = Assert.Single((await playerReviews.GetForPlayerAsync(reviewed.Id, 0, 10, Ct)).Items);
        ServiceReviewItem review = Assert.Single((await serviceReviews.GetForPlayerAsync(reviewed.Id, 0, 10, Ct)).Items);
        Assert.Equal(("Smazaný účet", (Guid?)null, "Super"), (recommendation.AuthorName, recommendation.AuthorImageId, recommendation.Comment));
        Assert.Equal(("Smazaný účet", (Guid?)null), (review.AuthorName, review.AuthorImageId));
        Assert.Equal(new RatingSummary(4, 1), (await playerReviews.GetSummariesAsync([reviewed.Id], Ct))[reviewed.Id]);
    }

    [Fact]
    public async Task Written_reviews_of_an_erased_profile_are_deleted()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        (CustomerProfile author, _) = await AddBothAsync(profiles, userId, "jana");
        (CustomerProfile other, _) = await AddBothAsync(profiles, Guid.CreateVersion7(), "eva");
        (_, PlayerProfile reviewed) = await AddBothAsync(profiles, Guid.CreateVersion7(), "petr");
        PlayerReviewRepository playerReviews = new(this.factory!);
        ServiceReviewRepository serviceReviews = new(this.factory!);
        await playerReviews.UpsertAsync(Recommendation(reviewed.Id, author.Id), Ct);
        await playerReviews.UpsertAsync(Recommendation(reviewed.Id, other.Id) with { Rating = 2 }, Ct);
        await serviceReviews.UpsertAsync(Review(reviewed.Id, author.Id), Ct);
        await serviceReviews.UpsertAsync(Review(reviewed.Id, other.Id), Ct);
        await this.Eraser.EraseAsync(userId, Start, Ct);
        Assert.Equal(2, await this.Eraser.CountWrittenReviewsAsync(userId, Ct));

        await this.Eraser.DeleteWrittenReviewsAsync(userId, Ct);
        Assert.Equal(0, await this.Eraser.CountWrittenReviewsAsync(userId, Ct));

        Assert.Equal(new RatingSummary(2, 1), (await playerReviews.GetSummariesAsync([reviewed.Id], Ct))[reviewed.Id]);
        Assert.Equal(other.Id, Assert.Single((await serviceReviews.GetForPlayerAsync(reviewed.Id, 0, 10, Ct)).Items).AuthorProfileId);
    }

    [Fact]
    public async Task Received_reviews_are_deleted()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        (_, PlayerProfile player) = await AddBothAsync(profiles, userId, "jana");
        (CustomerProfile author, _) = await AddBothAsync(profiles, Guid.CreateVersion7(), "petr");
        await new PlayerReviewRepository(this.factory!).UpsertAsync(Recommendation(player.Id, author.Id), Ct);
        await new ServiceReviewRepository(this.factory!).UpsertAsync(Review(player.Id, author.Id), Ct);

        await this.Eraser.EraseAsync(userId, Start, Ct);

        await using ProfilesContext context = this.factory!.CreateDbContext();
        Assert.Equal(0, await context.PlayerReviews.CountAsync(Ct));
        Assert.Equal(0, await context.ServiceReviews.CountAsync(Ct));
    }

    [Fact]
    public async Task Shared_picture_is_not_returned()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        (CustomerProfile customer, PlayerProfile player) = await AddBothAsync(profiles, userId, "jana");
        (_, PlayerProfile other) = await AddBothAsync(profiles, Guid.CreateVersion7(), "petr");
        Guid shared = Guid.CreateVersion7();
        Guid sharedWithService = Guid.CreateVersion7();
        Guid own = Guid.CreateVersion7();
        Guid ownService = Guid.CreateVersion7();
        await using (ProfilesContext context = this.factory!.CreateDbContext())
        {
            await context.Customers.Where(c => c.Id == customer.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.ProfilePictureId, own), Ct);
            await context.Players.Where(p => p.Id == player.Id).ExecuteUpdateAsync(
                set => set.SetProperty(p => p.CardProfilePictureId, shared).SetProperty(p => p.BannerPictureId, sharedWithService), Ct);
            await context.Players.Where(p => p.Id == other.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.BackgroundServicesPictureId, shared), Ct);
        }

        await this.AddServiceAsync(player.Id, ownService);
        await this.AddServiceAsync(other.Id, sharedWithService);

        IReadOnlyList<Guid> unused = await this.Eraser.EraseAsync(userId, Start, Ct);

        Assert.Equal(new[] { own, ownService }.Order(), unused.Order());

        // The same rule for pictures the profile no longer showed.
        Guid replaced = Guid.CreateVersion7();
        Assert.Equal([replaced], await this.Eraser.GetUnusedPicturesAsync([shared, replaced, sharedWithService], Ct));
        Assert.Empty(await this.Eraser.GetUnusedPicturesAsync([], Ct));
    }

    [Fact]
    public async Task Display_name_is_free_again()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        await AddBothAsync(profiles, userId, "jana");

        await this.Eraser.EraseAsync(userId, Start, Ct);

        Assert.False(await profiles.IsDisplayNameTakenAsync("jana", Ct));
        await AddBothAsync(profiles, Guid.CreateVersion7(), "jana");
    }

    [Fact]
    public async Task Owners_are_found_by_display_name_and_by_an_erased_profile()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        Guid other = Guid.CreateVersion7();
        (_, PlayerProfile player) = await AddBothAsync(profiles, userId, "Jana_Šípková");
        await AddBothAsync(profiles, other, "JanaXŠípková");

        Assert.Equal([userId], await profiles.GetOwnersByDisplayNameAsync("jana_šípková", Ct));
        Assert.Empty(await profiles.GetOwnersByDisplayNameAsync("jana", Ct));

        await this.Eraser.EraseAsync(userId, Start, Ct);
        Assert.Empty(await profiles.GetOwnersByDisplayNameAsync("jana_šípková", Ct));
        Assert.Equal(userId, await profiles.GetOwnerUserIdAsync(player.Id, Ct));
    }

    [Fact]
    public async Task Erasing_twice_changes_nothing()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        (CustomerProfile customer, _) = await AddBothAsync(profiles, userId, "jana");

        await this.Eraser.EraseAsync(userId, Start, Ct);
        Assert.Empty(await this.Eraser.EraseAsync(userId, Start.AddDays(1), Ct));

        await using ProfilesContext context = this.factory!.CreateDbContext();
        Assert.Equal(Start, (await context.Customers.SingleAsync(c => c.Id == customer.Id, Ct)).ErasedAt);
    }

    [Fact]
    public async Task Change_that_was_running_cannot_bring_the_data_back()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        (CustomerProfile customer, PlayerProfile player) = await AddBothAsync(profiles, userId, "jana");

        await this.Eraser.EraseAsync(userId, Start, Ct);
        await Assert.ThrowsAsync<InvalidOperationException>(() => profiles.UpdateCustomerAsync(customer, Ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => profiles.UpdatePlayerAsync(player, Ct));

        Assert.False(await profiles.IsDisplayNameTakenAsync("jana", Ct));
    }

    [Fact]
    public async Task Lists_erased_profiles_of_both_kinds()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid userId = Guid.CreateVersion7();
        (CustomerProfile customer, PlayerProfile player) = await AddBothAsync(profiles, userId, "jana");
        await AddBothAsync(profiles, Guid.CreateVersion7(), "petr");

        await this.Eraser.EraseAsync(userId, Start, Ct);

        Assert.Equal(new[] { customer.Id, player.Id }.Order(), (await this.Eraser.GetErasedProfileIdsAsync(Ct)).Order());
    }

    [Fact]
    public async Task Finds_owners_without_a_user_until_they_are_erased()
    {
        ProfileRepository profiles = this.CreateProfiles();
        Guid[] gone = [Guid.CreateVersion7(), Guid.CreateVersion7()];
        Guid present = Guid.CreateVersion7();
        await AddBothAsync(profiles, gone[0], "jana");
        await AddBothAsync(profiles, gone[1], "petr");
        await AddBothAsync(profiles, present, "eva");
        await using (ZagejmiUsersContext users = new(this.usersOptions!))
        {
            users.Users.Add(new UserRecord
            {
                Id = present,
                UserName = "eva",
                Email = "eva@example.test",
                PendingEmailVerificationTokenHash = null,
                PasswordHash = "x",
                Gender = Gender.Female,
            });
            await users.SaveChangesAsync(Ct);
        }

        DateTimeOffset later = DateTimeOffset.UtcNow.AddHours(1);
        Assert.Equal(gone.Order(), (await this.Eraser.GetAbandonedUserIdsAsync(later, 10, Ct)).Order());
        Assert.Single(await this.Eraser.GetAbandonedUserIdsAsync(later, 1, Ct));
        Assert.Empty(await this.Eraser.GetAbandonedUserIdsAsync(later.AddHours(-2), 10, Ct));

        await this.Eraser.EraseAsync(gone[0], Start, Ct);
        Assert.Equal([gone[1]], await this.Eraser.GetAbandonedUserIdsAsync(later, 10, Ct));
    }

    private static PlayerReview Recommendation(Guid playerId, Guid authorId) => new()
    {
        Id = Guid.CreateVersion7(),
        PlayerProfileId = playerId,
        AuthorProfileId = authorId,
        Rating = 4,
        Comment = "Super",
        CreatedAt = Start,
        UpdatedAt = Start,
    };

    private static ServiceReview Review(Guid playerId, Guid authorId) => new()
    {
        Id = Guid.CreateVersion7(),
        OrderId = Guid.CreateVersion7(),
        ServiceId = Guid.CreateVersion7(),
        ServiceName = "Valorant duo",
        PlayerProfileId = playerId,
        AuthorProfileId = authorId,
        Rating = 5,
        CreatedAt = Start,
        UpdatedAt = Start,
    };

    private static async Task<(CustomerProfile Customer, PlayerProfile Player)> AddBothAsync(
        ProfileRepository profiles,
        Guid userId,
        string name)
    {
        CustomerProfile customer = new(Guid.CreateVersion7(), userId, name) { CreatedAt = DateTimeOffset.UtcNow };
        PlayerProfile player = new(Guid.CreateVersion7(), userId, name) { CreatedAt = DateTimeOffset.UtcNow, Description = "O mně" };
        await profiles.AddCustomerAsync(customer, Ct);
        await profiles.AddPlayerAsync(player, Ct);
        return (customer, player);
    }

    private ProfileEraser Eraser => new(this.factory!);

    private async Task SubscribeAsync(Guid customerId, Guid playerId)
    {
        await using ProfilesContext context = this.factory!.CreateDbContext();
        context.Subscriptions.Add(new SubscriptionRecord
        {
            Id = Guid.CreateVersion7(),
            Subscriber = await context.Customers.SingleAsync(c => c.Id == customerId, Ct),
            Subscribed = await context.Players.SingleAsync(p => p.Id == playerId, Ct),
            StartDate = Start,
        });
        await context.SaveChangesAsync(Ct);
    }

    private async Task AddServiceAsync(Guid playerId, Guid? imageId)
    {
        await using ProfilesContext context = this.factory!.CreateDbContext();
        context.PlayerServices.Add(new PlayerServiceRecord
        {
            Id = Guid.CreateVersion7(),
            PlayerProfileId = playerId,
            Name = "Valorant duo",
            Description = string.Empty,
            ImageId = imageId,
        });
        await context.SaveChangesAsync(Ct);
    }

    private ProfileRepository CreateProfiles()
    {
        Assert.SkipWhen(this.factory is null, $"Set {ConnectionVariable} to run the PostgreSQL profile tests.");
        return new ProfileRepository(this.factory!);
    }

    private sealed class TestContextFactory : IDbContextFactory<ProfilesContext>
    {
        private readonly DbContextOptions<ProfilesContext> options;

        public TestContextFactory(string connection)
        {
            this.options = new DbContextOptionsBuilder<ProfilesContext>()
                .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "profiles"))
                .Options;
        }

        public ProfilesContext CreateDbContext()
        {
            return new ProfilesContext(this.options);
        }
    }
}
