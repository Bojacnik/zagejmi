using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Passwords;
using Zagejmi.Application.Auth.RateLimiting;
using Zagejmi.Application.Auth.Tokens;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Auth.Users.BanUser;
using Zagejmi.Application.Auth.Users.DeleteUser;
using Zagejmi.Application.Auth.Users.EmailVerification;
using Zagejmi.Application.Images.Abstractions;
using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Orders.Messages;
using Zagejmi.Application.Orders.Notices;
using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Profiles.Reviews;
using Zagejmi.Application.Profiles.Reviews.Abstractions;
using Zagejmi.Application.Profiles.SearchPlayers;
using Zagejmi.Application.Profiles.SearchServices;
using Zagejmi.Application.Wallets;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Application.Wallets.GrantReward;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Images;
using Zagejmi.Domain.Orders;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Profiles.Players;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Tests;

/// <summary>
///     Everything a handler test needs, wired together in memory.
/// </summary>
internal sealed class TestWorld
{
    public TestWorld(long signUpBonus = 50)
    {
        this.WalletOptions = Options.Create(new WalletOptions { SignUpBonus = signUpBonus });
        this.Wallets = new FakeWalletRepository();
        this.Mailer = new EmailVerificationMailer(
            this.Tokens,
            new FakeLinkFactory(),
            this.Email,
            this.Clock,
            this.WalletOptions,
            NullLogger<EmailVerificationMailer>.Instance);
        this.GrantReward = new GrantRewardHandler(this.Wallets, this.Clock, this.WalletOptions);
    }

    public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 11, 13, 12, 0, 0, TimeSpan.Zero));

    public FakeUserRepository Users { get; } = new();

    public FakeBans Bans => this.bans ??= new FakeBans(this.Users);

    public FakeProfileRepository Profiles { get; } = new();

    public FakeProfileEraser ProfileEraser => this.profileEraser ??= new FakeProfileEraser(this.Users, this.Profiles);

    public FakePictures Pictures { get; } = new();

    public FakePlayerReviewRepository Reviews { get; } = new();

    public FakeServiceReviewRepository ServiceReviews { get; } = new();

    public FakeOrderRepository Orders => this.orders ??= new FakeOrderRepository(this.Wallets);

    /// <summary>
    ///     Stores an order of the player's service by the customer that has gone all the way to the given end.
    /// </summary>
    public Order AddOrder(
        Guid customerProfileId,
        Guid playerProfileId,
        OrderOutcome outcome = OrderOutcome.Delivered,
        bool complete = true,
        string serviceName = "Valorant duo",
        Guid? serviceId = null)
    {
        DateTimeOffset now = this.Clock.GetUtcNow();
        Order order = Order.Place(
            customerProfileId, playerProfileId, serviceId ?? Guid.CreateVersion7(), serviceName, null, 0, 1, 10, now, TimeSpan.FromHours(48));
        order.Accept(now);
        order.Finish(outcome, now, TimeSpan.FromHours(72));
        if (complete)
        {
            order.Confirm(now);
        }

        this.Orders.Stored[order.Id] = order.ToSnapshot();
        return order;
    }

    public FakeWalletRepository Wallets { get; }

    public FakeTopUpRepository TopUps => this.topUps ??= new FakeTopUpRepository(this.Wallets);

    public FakePayoutRepository Payouts => this.payouts ??= new FakePayoutRepository(this.Wallets);

    public FakeEmailSender Email { get; } = new();

    public FakeTokenService Tokens { get; } = new();

    public IOptions<WalletOptions> WalletOptions { get; }

    private FakeBans? bans;

    private FakeProfileEraser? profileEraser;

    private FakeOrderRepository? orders;

    private FakeTopUpRepository? topUps;

    private FakePayoutRepository? payouts;

    public EmailVerificationMailer Mailer { get; }

    public GrantRewardHandler GrantReward { get; }

    public FakeClientAddress ClientAddress { get; } = new();

    public FakeAttemptLimiter Attempts { get; } = new();

    public AuthRateLimitOptions RateLimitOptions { get; } = new();

    public AuthRateLimiter RateLimiter => new(this.Attempts, this.ClientAddress, Options.Create(this.RateLimitOptions));

    public AccountDeletionCheck DeletionCheck(FakeOrderRepository? ownOrders = null) =>
        new(this.Profiles, ownOrders ?? this.Orders, this.Wallets, this.TopUps, this.Payouts);

    public AccountEraser Eraser(FakeOrderRepository? ownOrders = null) =>
        new(
            this.ProfileEraser,
            this.Profiles,
            ownOrders ?? this.Orders,
            this.Wallets,
            this.Payouts,
            this.Pictures,
            this.Pictures,
            this.Clock,
            NullLogger<AccountEraser>.Instance);

    public BanCompleter BanCompleter() =>
        new(this.Bans, this.ProfileEraser, this.OrderCanceller(this.Orders), this.Eraser(), this.Clock);

    public BanRules BanRules(IOptions<AdminOptions> admins) =>
        new(this.Users, this.Profiles, this.Payouts, this.Bans, admins);

    public OpenOrderCanceller OrderCanceller(FakeOrderRepository stored) =>
        new(this.Profiles, stored, new OrderMoney(stored, this.Wallets, Options.Create(new OrderOptions())), this.Clock);

    public DeleteUserHandler DeleteUser(FakeOrderRepository? ownOrders = null)
    {
        FakeOrderRepository stored = ownOrders ?? this.Orders;
        return new DeleteUserHandler(
            this.Users,
            this.OrderCanceller(stored),
            this.DeletionCheck(stored),
            this.Eraser(stored),
            this.Email,
            new FakePasswordHasher(),
            this.RateLimiter,
            NullLogger<DeleteUserHandler>.Instance);
    }

    /// <summary>
    ///     Adds a user with a customer profile; the password is always "heslo123".
    /// </summary>
    public (User User, CustomerProfile Customer) AddUser(string userName, bool verified, string? email = null)
    {
        User user = new(Guid.CreateVersion7())
        {
            AuthCredentials = new AuthCredentials(
                userName,
                "hash:heslo123",
                email ?? $"{userName}@example.test",
                verified ? this.Clock.GetUtcNow() : null),
        };

        CustomerProfile customer = new(Guid.CreateVersion7(), user.Id, userName);
        this.Users.Items.Add(user);
        this.Profiles.Customers.Add(customer);
        return (user, customer);
    }
}

internal sealed class FakeClock : TimeProvider
{
    private DateTimeOffset now;

    public FakeClock(DateTimeOffset now)
    {
        this.now = now;
    }

    public override DateTimeOffset GetUtcNow()
    {
        return this.now;
    }

    public void Advance(TimeSpan by)
    {
        this.now += by;
    }
}

/// <summary>
///     Remembers whose profiles were erased; the real work is tested against PostgreSQL.
/// </summary>
internal sealed class FakeProfileEraser(FakeUserRepository users, FakeProfileRepository profiles) : IProfileEraser
{
    public List<Guid> Erased { get; } = [];

    /// <summary>Gets the pictures each user leaves behind.</summary>
    public Dictionary<Guid, IReadOnlyList<Guid>> Left { get; } = [];

    /// <summary>Gets the users whose written reviews were deleted.</summary>
    public HashSet<Guid> ReviewsDeleted { get; } = [];

    public Task DeleteWrittenReviewsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        this.ReviewsDeleted.Add(userId);
        this.Written.Remove(userId);
        return Task.CompletedTask;
    }

    /// <summary>Gets how many reviews each user wrote.</summary>
    public Dictionary<Guid, int> Written { get; } = [];

    public Task<int> CountWrittenReviewsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Written.GetValueOrDefault(userId));

    /// <summary>Gets the pictures somebody still shows.</summary>
    public HashSet<Guid> Used { get; } = [];

    /// <summary>Gets the users whose erasing fails.</summary>
    public HashSet<Guid> Failing { get; } = [];

    public Task<IReadOnlyList<Guid>> EraseAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        if (this.Failing.Contains(userId))
        {
            throw new InvalidOperationException("The database is away.");
        }

        this.Erased.Add(userId);
        return Task.FromResult(this.Left.GetValueOrDefault(userId, []));
    }

    public Task<IReadOnlyList<Guid>> GetUnusedPicturesAsync(
        IReadOnlyCollection<Guid> pictureIds,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. pictureIds.Where(id => !this.Used.Contains(id))]);

    public Task<IReadOnlyList<Guid>> GetAbandonedUserIdsAsync(
        DateTimeOffset createdBefore,
        int take,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Guid>>(
        [
            .. profiles.Customers
                .Where(c => c.CreatedAt < createdBefore && users.Items.All(u => u.Id != c.UserId) && !this.Erased.Contains(c.UserId))
                .Select(c => c.UserId)
                .Take(take),
        ]);

    public Task<IReadOnlyList<Guid>> GetErasedProfileIdsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Guid>>(
        [
            .. profiles.Customers.Where(c => this.Erased.Contains(c.UserId)).Select(c => c.Id),
            .. profiles.Players.Where(p => this.Erased.Contains(p.UserId)).Select(p => p.Id),
        ]);
}

/// <summary>
///     Picture files and their rows in memory.
/// </summary>
internal sealed class FakePictures : IImageStorage, IImageBlobRepository
{
    public Dictionary<Guid, ImageBlob> Rows { get; } = [];

    public HashSet<string> Files { get; } = [];

    /// <summary>Gets or sets what the storage answers while it is down.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Gets or sets what runs right after a file was deleted.</summary>
    public Action? FileDeleted { get; set; }

    /// <summary>
    ///     Adds a picture uploaded for a profile.
    /// </summary>
    public Guid Add(Guid? profileId = null)
    {
        Guid id = Guid.CreateVersion7();
        ImageBlob blob = new()
        {
            Id = id,
            BlobKey = $"profiles/{profileId ?? Guid.CreateVersion7()}/{id}.webp",
            ContentType = "image/webp",
            SizeBytes = 1,
            Width = 1,
            Height = 1,
            CreatedAt = DateTimeOffset.UnixEpoch,
            Sha256Hash = id.ToString("N"),
        };
        this.Rows.Add(id, blob);
        this.Files.Add(blob.BlobKey);
        return id;
    }

    public Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (this.Failure is { } failure)
        {
            throw failure;
        }

        this.Files.Remove(key);
        this.FileDeleted?.Invoke();
        return Task.CompletedTask;
    }

    public Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        this.Rows.Remove(id);
        return Task.CompletedTask;
    }

    public Task<ImageBlob?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult(this.Rows.GetValueOrDefault(id));

    public Task<string> UploadAsync(string key, Stream content, string contentType, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<string> GetAccessUrlAsync(string key, TimeSpan expiry, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<ImageBlob?> GetByBlobKeyAsync(string blobKey, CancellationToken ct = default) => throw new NotSupportedException();

    public Task<IReadOnlyList<Guid>> GetIdsByProfilesAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Guid>>(
        [
            .. this.Rows.Values
                .Where(r => profileIds.Any(id => r.BlobKey.StartsWith($"profiles/{id}/", StringComparison.Ordinal)))
                .Select(r => r.Id),
        ]);

    public Task<ImageBlob?> GetBySha256HashAsync(string sha256Hash, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public Task AddAsync(ImageBlob blob, CancellationToken ct = default) => throw new NotSupportedException();
}

internal sealed class FakeUserRepository : IUserRepository
{
    public List<User> Items { get; } = [];

    public int Updates { get; private set; }

    /// <summary>Gets or sets what runs once right before the next user is removed.</summary>
    public Func<Task>? BeforeRemove { get; set; }

    public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(this.Items.FirstOrDefault(u => u.Id == id));
    }

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Items.Any(u => u.Id == id));

    public Task<Guid> AddAsync(User entity, CancellationToken cancellationToken = default)
    {
        this.Items.Add(entity);
        return Task.FromResult(entity.Id);
    }

    public Task UpdateAsync(User entity, CancellationToken cancellationToken = default)
    {
        this.Updates++;
        return Task.CompletedTask;
    }

    public async Task RemoveAsync(Guid entityId, CancellationToken cancellationToken = default)
    {
        if (this.BeforeRemove is { } faster)
        {
            this.BeforeRemove = null;
            await faster();
        }

        cancellationToken.ThrowIfCancellationRequested();
        this.Items.RemoveAll(u => u.Id == entityId);
    }

    public Dictionary<string, Guid> SignUpBonusClaims { get; } = [];

    public Task<bool> IsUserNameOrEmailTakenAsync(string userName, string email, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(this.Items.Any(u =>
            Same(u.AuthCredentials.UserName, userName)
            || Same(u.AuthCredentials.Email, email)
            || Same(u.AuthCredentials.UserName, email)
            || Same(u.AuthCredentials.Email, userName)));
    }

    public Task<User?> GetByUserNameOrEmailAsync(string userNameOrEmail, CancellationToken cancellationToken = default)
    {
        string identifier = userNameOrEmail.Trim();
        bool isEmail = identifier.Contains('@', StringComparison.Ordinal);
        return Task.FromResult(this.Items.FirstOrDefault(u =>
            Same(isEmail ? u.AuthCredentials.Email : u.AuthCredentials.UserName, identifier)));
    }

    public Task<bool> TryClaimSignUpBonusAsync(Guid userId, string canonicalEmail, CancellationToken cancellationToken = default)
    {
        Guid owner = this.SignUpBonusClaims.TryAdd(canonicalEmail, userId) ? userId : this.SignUpBonusClaims[canonicalEmail];
        return Task.FromResult(owner == userId);
    }

    public Task<int> HidePlainBonusClaimsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

    private static bool Same(string a, string b)
    {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
///     Bans in memory; like the real table, storing one removes the user.
/// </summary>
internal sealed class FakeBans(FakeUserRepository users) : IAccountBanRepository
{
    public Dictionary<Guid, AccountBan> Items { get; } = [];

    public HashSet<string> Mailboxes { get; } = [];

    public HashSet<Guid> Finished { get; } = [];

    /// <summary>Gets or sets what runs once right before the next ban is stored.</summary>
    public Action? BeforeBan { get; set; }

    public Task<AccountBan?> TryBanAsync(AccountBan ban, string? canonicalEmail, CancellationToken cancellationToken = default)
    {
        this.BeforeBan?.Invoke();
        this.BeforeBan = null;
        string? mailbox = canonicalEmail ?? users.SignUpBonusClaims.Where(c => c.Value == ban.UserId).Select(c => c.Key).FirstOrDefault();
        AccountBan stored = ban with { BlocksEmail = mailbox is not null };
        if (!this.Items.TryAdd(ban.UserId, stored))
        {
            return Task.FromResult<AccountBan?>(null);
        }

        if (mailbox is not null)
        {
            this.Mailboxes.Add(mailbox);
        }

        users.Items.RemoveAll(u => u.Id == ban.UserId);
        return Task.FromResult<AccountBan?>(stored);
    }

    public Task<AccountBan?> GetAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Items.GetValueOrDefault(userId));

    public Task<bool> IsEmailBannedAsync(string canonicalEmail, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Mailboxes.Contains(canonicalEmail));

    public Task<bool> CanBlockDeletedAsync(Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(users.SignUpBonusClaims.ContainsValue(userId));

    public Task<IReadOnlyList<Guid>> GetUnfinishedAsync(int take, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Guid>>(
            [.. this.Items.Values.OrderBy(b => b.BannedAt).Select(b => b.UserId).Where(id => !this.Finished.Contains(id)).Take(take)]);

    public Task FinishAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        this.Finished.Add(userId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeProfileRepository : IProfileRepository
{
    public List<CustomerProfile> Customers { get; } = [];

    public List<PlayerProfile> Players { get; } = [];

    public List<PlayerService> Services { get; } = [];

    public Task<Guid?> GetOwnerUserIdAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Customers.FirstOrDefault(c => c.Id == profileId)?.UserId
                        ?? this.Players.FirstOrDefault(p => p.Id == profileId)?.UserId);

    public Task<IReadOnlyDictionary<Guid, ProfileCard>> GetProfileCardsAsync(
        IReadOnlyCollection<Guid> profileIds,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<Guid, ProfileCard> cards = this.Customers
            .Select(c => new ProfileCard(c.Id, c.DisplayName, c.ProfilePicture))
            .Concat(this.Players.Select(p => new ProfileCard(p.Id, p.DisplayName, p.CardProfilePicture)))
            .Where(c => profileIds.Contains(c.ProfileId))
            .ToDictionary(c => c.ProfileId);
        return Task.FromResult(cards);
    }

    public Task<CustomerProfile?> GetCustomerByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(this.Customers.FirstOrDefault(c => c.UserId == userId));
    }

    public Task<PlayerProfile?> GetPlayerByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(this.Players.FirstOrDefault(p => p.UserId == userId));
    }

    public Task AddCustomerAsync(CustomerProfile profile, CancellationToken cancellationToken = default)
    {
        this.Customers.Add(profile);
        return Task.CompletedTask;
    }

    public Task<PlayerProfile?> GetPlayerByIdAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Players.FirstOrDefault(p => p.Id == profileId));

    public Task<IReadOnlyList<Guid>> GetOwnersByDisplayNameAsync(string displayName, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Guid>>(
        [
            .. this.Customers.Where(c => Same(c.DisplayName, displayName)).Select(c => c.UserId)
                .Union(this.Players.Where(p => Same(p.DisplayName, displayName)).Select(p => p.UserId)),
        ]);

    public Task<bool> IsDisplayNameTakenAsync(string displayName, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task AddPlayerAsync(PlayerProfile profile, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PagedResult<PlayerProfile>> SearchPlayersAsync(
        ServiceSearchFilter filter,
        PlayerSort sort,
        int skip,
        int take,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<PlayerService>> GetAvailableServicesAsync(
        IReadOnlyCollection<Guid> playerProfileIds,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<PagedResult<ServiceListItem>> SearchServicesAsync(
        ServiceSearchFilter filter,
        int skip,
        int take,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task UpdateCustomerAsync(CustomerProfile profile, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task UpdatePlayerAsync(PlayerProfile profile, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<PlayerService>> GetPlayerServicesAsync(
        Guid playerProfileId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PlayerService>>([.. this.Services.Where(x => x.PlayerProfileId == playerProfileId)]);

    public Task<int> CountPlayerServicesAsync(Guid playerProfileId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task AddPlayerServiceAsync(PlayerService service, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<long>> GetAvailablePricesAsync(string priceUnit, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<long>>([.. this.Services.Where(s => s.IsAvailable && s.PriceUnit == priceUnit).Select(s => s.Price)]);

    public Task<PlayerService?> GetPlayerServiceAsync(Guid serviceId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Services.FirstOrDefault(x => x.Id == serviceId));

    public Task UpdatePlayerServiceAsync(PlayerService service, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task DeletePlayerServiceAsync(Guid serviceId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
///     In-memory ledger with the same rules as the PostgreSQL repository.
/// </summary>
internal sealed class FakeWalletRepository : IWalletRepository
{
    public List<Account> Accounts { get; } =
    [
        Account.Restore(SystemAccounts.PromoBudgetId, AccountKind.PromoBudget, null, 0),
        Account.Restore(SystemAccounts.EscrowId, AccountKind.Escrow, null, 0),
        Account.Restore(SystemAccounts.PlatformRevenueId, AccountKind.PlatformRevenue, null, 0),
        Account.Restore(SystemAccounts.TopUpClearingId, AccountKind.TopUpClearing, null, 0),
        Account.Restore(SystemAccounts.PayoutClearingId, AccountKind.PayoutClearing, null, 0),
    ];

    public long Balance(Guid accountId) => this.Accounts.Single(a => a.Id == accountId).Balance;

    public List<LedgerTransaction> Posted { get; } = [];

    public List<BonusGrant> Grants { get; } = [];

    public Task<Account> GetOrOpenAccountAsync(Guid profileId, AccountKind kind, CancellationToken cancellationToken = default)
    {
        Account? account = this.Accounts.FirstOrDefault(a => a.OwnerProfileId == profileId && a.Kind == kind);
        if (account is null)
        {
            account = Account.OpenForProfile(kind, profileId);
            this.Accounts.Add(account);
        }

        return Task.FromResult(account);
    }

    public Task<IReadOnlyList<Account>> GetAccountsAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<Account>>([.. this.Accounts.Where(a => a.OwnerProfileId == profileId)]);
    }

    public Task<PostOutcome> PostAsync(
        LedgerTransaction transaction,
        BonusGrant? newGrant = null,
        CancellationToken cancellationToken = default)
    {
        if (this.Posted.Any(t => t.Type == transaction.Type && t.IdempotencyKey == transaction.IdempotencyKey))
        {
            return Task.FromResult(PostOutcome.AlreadyPosted);
        }

        List<BonusGrant> grants = [.. this.Grants];
        if (newGrant is not null)
        {
            grants.Add(BonusGrant.Restore(
                newGrant.Id,
                newGrant.CustomerProfileId,
                newGrant.Amount,
                Goin.Zero,
                newGrant.Reason,
                newGrant.GrantedAt,
                newGrant.ExpiresAt));
        }

        // Check everything first so a failed posting changes nothing.
        foreach (IGrouping<Guid, LedgerEntry> account in transaction.Entries.GroupBy(e => e.AccountId))
        {
            Account target = this.Accounts.Single(a => a.Id == account.Key);
            if (target.IsUserAccount && target.Balance + account.Sum(e => e.Amount) < 0)
            {
                return Task.FromResult(PostOutcome.InsufficientFunds);
            }
        }

        foreach (IGrouping<Guid, LedgerEntry> grant in transaction.Entries
                     .Where(e => e.AccountKind == AccountKind.CustomerBonus)
                     .GroupBy(e => e.BonusGrantId!.Value))
        {
            BonusGrant target = grants.Single(g => g.Id == grant.Key);
            long remaining = target.Remaining.Amount + grant.Sum(e => e.Amount);
            if (remaining < 0 || remaining > target.Amount.Amount)
            {
                return Task.FromResult(PostOutcome.InsufficientFunds);
            }
        }

        foreach (LedgerEntry entry in transaction.Entries)
        {
            this.Accounts.Single(a => a.Id == entry.AccountId).Apply(entry);
            if (entry.AccountKind == AccountKind.CustomerBonus)
            {
                grants.Single(g => g.Id == entry.BonusGrantId).Apply(entry);
            }
        }

        this.Grants.Clear();
        this.Grants.AddRange(grants);
        this.Posted.Add(transaction);
        return Task.FromResult(PostOutcome.Posted);
    }

    public Task<IReadOnlyList<BonusGrant>> GetExpiredGrantsAsync(
        DateTimeOffset now,
        int take,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<BonusGrant>>(
            [.. this.Grants.Where(g => g.Remaining.Amount > 0 && g.ExpiresAt <= now).OrderBy(g => g.ExpiresAt).Take(take)]);
    }

    public Task<IReadOnlyList<BonusGrant>> GetActiveGrantsAsync(
        Guid customerProfileId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<BonusGrant>>(
        [
            .. this.Grants
                .Where(g => g.CustomerProfileId == customerProfileId && g.Remaining.Amount > 0 && g.ExpiresAt > now)
                .OrderBy(g => g.ExpiresAt),
        ]);
    }

    public Task<IReadOnlyList<WalletHistoryItem>> GetHistoryAsync(
        IReadOnlyCollection<Guid> accountIds,
        int skip,
        int take,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IReadOnlyList<WalletHistoryItem>>(
        [
            .. this.Posted
                .Where(t => t.Entries.Any(e => accountIds.Contains(e.AccountId)))
                .OrderByDescending(t => t.CreatedAt)
                .Skip(skip)
                .Take(take)
                .Select(t => new WalletHistoryItem(
                    t.Id,
                    t.Type,
                    t.Description,
                    t.CreatedAt,
                    t.Entries.Where(e => accountIds.Contains(e.AccountId) && e.Funding == Funding.Paid).Sum(e => e.Amount),
                    t.Entries.Where(e => accountIds.Contains(e.AccountId) && e.Funding == Funding.Bonus).Sum(e => e.Amount))),
        ]);
    }
}

internal sealed class FakeEmailSender : IEmailSender
{
    public List<(string To, string Subject, string Body)> Sent { get; } = [];

    public bool Fail { get; set; }

    public Task SendEmailAsync(string toEmail, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        if (this.Fail)
        {
            throw new InvalidOperationException("SMTP is down.");
        }

        this.Sent.Add((toEmail, subject, htmlBody));
        return Task.CompletedTask;
    }
}

internal sealed class FakeTokenService : IEmailVerificationTokenService
{
    private int counter;

    public string LastToken { get; private set; } = string.Empty;

    public string GenerateToken()
    {
        this.LastToken = $"token-{++this.counter}";
        return this.LastToken;
    }

    public string HashToken(string token)
    {
        return $"hash:{token}";
    }
}

internal sealed class FakeLinkFactory : IEmailVerificationLinkFactory
{
    public string Create(Guid userId, string token)
    {
        return $"https://zagejmi.test/verify-email?userId={userId}&token={token}";
    }
}

internal sealed class FakePasswordHasher : IPasswordHasher
{
    /// <summary>Gets how many times the expensive hash was computed.</summary>
    public int Computations { get; private set; }

    public string Hash(string password)
    {
        this.Computations++;
        return $"hash:{password}";
    }

    public bool Verify(string passwordHash, string password)
    {
        this.Computations++;
        return passwordHash == $"hash:{password}" || passwordHash == $"legacy:{password}";
    }

    public bool NeedsRehash(string passwordHash)
    {
        return passwordHash.StartsWith("legacy:", StringComparison.Ordinal);
    }
}

internal sealed class FakeAccessTokens : ITokenService
{
    public string GenerateToken(User user)
    {
        return $"jwt:{user.Id}";
    }
}

/// <summary>
///     In-memory list of revoked access tokens.
/// </summary>
internal sealed class FakeAccessTokenRevocations : IAccessTokenRevocations
{
    public List<Entry> Revoked { get; } = [];

    public Task RevokeAsync(
        Guid userId,
        string jwtId,
        DateTimeOffset expiresAt,
        string reason,
        CancellationToken cancellationToken = default)
    {
        this.Revoked.Add(new Entry(userId, jwtId, expiresAt, reason));
        return Task.CompletedTask;
    }

    public Task<bool> IsRevokedAsync(string jwtId, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(this.Revoked.Exists(e => e.JwtId == jwtId));
    }

    internal sealed record Entry(Guid UserId, string JwtId, DateTimeOffset ExpiresAt, string Reason);
}

/// <summary>
///     In-memory orders with the database's rules: a transition is saved only from the expected status, and the order
///     change and its money (posted through <see cref="FakeWalletRepository" />) succeed or fail together.
/// </summary>
internal sealed class FakeOrderRepository : IOrderRepository, IOrderNoticeRepository, IOrderMessageRepository
{
    private readonly FakeWalletRepository wallets;

    public FakeOrderRepository(FakeWalletRepository wallets)
    {
        this.wallets = wallets;
    }

    public Dictionary<Guid, OrderSnapshot> Stored { get; } = [];

    public List<StoredNotice> Notices { get; } = [];

    public List<OrderMessage> Messages { get; } = [];

    public Task<OrderMessageOutcome> AddAsync(OrderMessage message, CancellationToken cancellationToken = default)
    {
        if (!OrderMessage.CanWrite(this.Stored[message.OrderId].Status))
        {
            return Task.FromResult(OrderMessageOutcome.OrderClosed);
        }

        if (!this.Messages.Any(m => m.OrderId == message.OrderId && m.From == message.From && m.ReadAt is null))
        {
            OrderNotice notice = OrderNotices.For(message);
            this.Notices.Add(new StoredNotice(message.OrderId, notice.Kind, notice.Recipient) { SendAfter = notice.SendAfter });
        }

        this.Messages.Add(message);
        return Task.FromResult(OrderMessageOutcome.Saved);
    }

    public Task<IReadOnlyList<OrderMessage>> GetAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OrderMessage>>([.. this.Messages.Where(m => orderIds.Contains(m.OrderId))]);

    public Task<bool> HasUnreadAsync(Guid orderId, OrderRole reader, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Messages.Any(m => m.OrderId == orderId && m.From != reader && m.ReadAt is null));

    // Whose messages may change comes from SQL and is covered by OrderRepositoryTests.
    public Task MarkReadAsync(
        IReadOnlyCollection<Guid> messageIds,
        OrderRole reader,
        Guid readerProfileId,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        for (int i = 0; i < this.Messages.Count; i++)
        {
            if (messageIds.Contains(this.Messages[i].Id) && this.Messages[i].From != reader)
            {
                this.Messages[i] = this.Messages[i] with { ReadAt = now };
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveFromClosedAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default)
    {
        this.Messages.RemoveAll(m => this.Stored[m.OrderId] is var o
                                     && !OrderMessage.CanWrite(o.Status)
                                     && profileIds.Contains(m.From == OrderRole.Customer ? o.CustomerProfileId : o.PlayerProfileId));
        return Task.CompletedTask;
    }

    Task<IReadOnlyList<DueOrderNotice>> IOrderNoticeRepository.GetDueAsync(DateTimeOffset now, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DueOrderNotice>>(
        [
            .. this.Notices
                .Where(n => n.Result is null && n.SendAfter <= now)
                .OrderBy(n => n.SendAfter)
                .Take(take)
                .Select(n => new DueOrderNotice(n.Id, n.OrderId, n.Kind, n.Recipient, n.Attempts)),
        ]);

    public Task CompleteAsync(Guid id, OrderNoticeResult result, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        this.Notices.Single(n => n.Id == id).Result = result;
        return Task.CompletedTask;
    }

    public Task RetryAsync(Guid id, DateTimeOffset sendAfter, CancellationToken cancellationToken = default)
    {
        StoredNotice notice = this.Notices.Single(n => n.Id == id);
        notice.SendAfter = sendAfter;
        notice.Attempts++;
        return Task.CompletedTask;
    }

    public Task<Order?> GetAsync(Guid orderId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Stored.TryGetValue(orderId, out OrderSnapshot? s) ? Order.Restore(s) : null);

    // The other numbers come from SQL and are covered by OrderRepositoryTests.
    public Task<IReadOnlyDictionary<Guid, PlayerOrderStats>> GetPlayerStatsAsync(
        IReadOnlyCollection<Guid> playerProfileIds,
        DateTimeOffset recentSince,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, PlayerOrderStats>>(this.Stored.Values
            .Where(s => playerProfileIds.Contains(s.PlayerProfileId)
                        && s.Status == OrderStatus.Completed
                        && s.Outcome == OrderOutcome.Delivered)
            .CountBy(s => s.PlayerProfileId)
            .ToDictionary(c => c.Key, c => PlayerOrderStats.None with { Completed = c.Value }));

    public async Task<OrderWriteOutcome> PlaceAsync(Order order, LedgerTransaction? payment, OrderMessage? message, CancellationToken cancellationToken = default)
    {
        if (payment is not null && await this.wallets.PostAsync(payment, null, cancellationToken) != PostOutcome.Posted)
        {
            return OrderWriteOutcome.InsufficientFunds;
        }

        if (message is not null)
        {
            this.Messages.Add(message);
        }

        this.Stored[order.Id] = order.ToSnapshot();
        this.Notices.AddRange(OrderNotices.For(order).Select(n => new StoredNotice(order.Id, n.Kind, n.Recipient) { SendAfter = n.SendAfter }));
        return OrderWriteOutcome.Saved;
    }

    /// <summary>Gets or sets how many of the next changes find the order changed by somebody else.</summary>
    public int Conflicts { get; set; }

    public async Task<OrderWriteOutcome> SaveTransitionAsync(
        Order order,
        OrderStatus previousStatus,
        LedgerTransaction? money,
        DateTimeOffset? refundedBonusUsableUntil,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (this.Conflicts > 0)
        {
            this.Conflicts--;
            return OrderWriteOutcome.StateChanged;
        }

        if (this.Stored[order.Id].Status != previousStatus)
        {
            return OrderWriteOutcome.StateChanged;
        }

        if (money is not null)
        {
            if (await this.wallets.PostAsync(money, null, cancellationToken) != PostOutcome.Posted)
            {
                return OrderWriteOutcome.InsufficientFunds;
            }

            if (refundedBonusUsableUntil is { } until)
            {
                foreach (Guid grantId in money.Entries
                             .Where(e => e.AccountKind == AccountKind.CustomerBonus && e.Amount > 0)
                             .Select(e => e.BonusGrantId!.Value)
                             .Distinct())
                {
                    int index = this.wallets.Grants.FindIndex(g => g.Id == grantId);
                    BonusGrant g = this.wallets.Grants[index];
                    if (g.ExpiresAt < until)
                    {
                        this.wallets.Grants[index] = BonusGrant.Restore(
                            g.Id, g.CustomerProfileId, g.Amount, g.Remaining, g.Reason, g.GrantedAt, until);
                    }
                }
            }
        }

        this.Stored[order.Id] = order.ToSnapshot();
        this.Notices.AddRange(OrderNotices.For(order).Select(n => new StoredNotice(order.Id, n.Kind, n.Recipient) { SendAfter = n.SendAfter }));
        return OrderWriteOutcome.Saved;
    }

    public Task<EscrowFunding> GetEscrowFundingAsync(Guid orderId, CancellationToken cancellationToken = default)
    {
        LedgerTransaction? payment = this.wallets.Posted.FirstOrDefault(
            t => t.Type == LedgerTransactionType.OrderPayment && t.IdempotencyKey == $"order:{orderId}");
        if (payment is null)
        {
            return Task.FromResult(EscrowFunding.Empty);
        }

        List<LedgerEntry> escrow = [.. payment.Entries.Where(e => e.AccountKind == AccountKind.Escrow)];
        return Task.FromResult(new EscrowFunding(
            escrow.Where(e => e.Funding == Funding.Paid).Sum(e => e.Amount),
            [.. escrow.Where(e => e.Funding == Funding.Bonus).Select(e => new BonusPart(e.BonusGrantId!.Value, e.Amount))]));
    }

    public Task<PagedResult<Order>> ListForCustomerAsync(Guid customerProfileId, int skip, int take, CancellationToken cancellationToken = default) =>
        this.List(s => s.CustomerProfileId == customerProfileId, skip, take);

    public Task<PagedResult<Order>> ListForPlayerAsync(Guid playerProfileId, int skip, int take, CancellationToken cancellationToken = default) =>
        this.List(s => s.PlayerProfileId == playerProfileId, skip, take);

    public Task<IReadOnlyList<Order>> GetDueAsync(DateTimeOffset now, int take, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Order>>(
        [
            .. this.Stored.Values
                .Where(s => (s.Status == OrderStatus.Pending && s.AcceptDeadline <= now)
                            || (s.Status == OrderStatus.Finished && s.ConfirmDeadline <= now))
                .Take(take)
                .Select(Order.Restore),
        ]);

    public Task<IReadOnlyList<Order>> GetDisputedAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Order>>(
            [.. this.Stored.Values.Where(s => s.Status == OrderStatus.Disputed).OrderBy(s => s.DisputedAt).Select(Order.Restore)]);

    public Task<IReadOnlyList<Order>> GetUnsettledAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Order>>(
        [
            .. this.Stored.Values
                .Where(s => (profileIds.Contains(s.CustomerProfileId) || profileIds.Contains(s.PlayerProfileId))
                            && s.Status is (OrderStatus.Finished or OrderStatus.Disputed))
                .Select(Order.Restore),
        ]);

    public Task<IReadOnlyList<Order>> GetOpenAsync(IReadOnlyCollection<Guid> profileIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Order>>(
        [
            .. this.Stored.Values
                .Where(s => s.Status is OrderStatus.Pending or OrderStatus.Active
                            && (profileIds.Contains(s.CustomerProfileId) || profileIds.Contains(s.PlayerProfileId)))
                .Select(Order.Restore),
        ]);

    public Task<bool> HasReviewableOrderAsync(Guid customerProfileId, Guid playerProfileId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Stored.Values.Any(s => s.CustomerProfileId == customerProfileId
                                                   && s.PlayerProfileId == playerProfileId
                                                   && s.Status == OrderStatus.Completed
                                                   && s.Outcome == OrderOutcome.Delivered
                                                   && !s.IsBonusOnly));

    internal sealed record StoredNotice(Guid OrderId, OrderNoticeKind Kind, OrderNoticeRecipient Recipient)
    {
        public Guid Id { get; } = Guid.CreateVersion7();

        public DateTimeOffset SendAfter { get; set; }

        public int Attempts { get; set; }

        public OrderNoticeResult? Result { get; set; }
    }

    private Task<PagedResult<Order>> List(Func<OrderSnapshot, bool> filter, int skip, int take)
    {
        List<OrderSnapshot> all = [.. this.Stored.Values.Where(filter).OrderByDescending(s => s.CreatedAt)];
        return Task.FromResult(new PagedResult<Order>([.. all.Skip(skip).Take(take).Select(Order.Restore)], all.Count));
    }
}

/// <summary>
///     In-memory reviews with the same upsert semantics as the database (one per author and player; an update keeps
///     the original ID and creation time).
/// </summary>
internal sealed class FakePlayerReviewRepository : IPlayerReviewRepository
{
    public List<PlayerReview> Items { get; } = [];

    public Func<Guid, (string Name, Guid? ImageId)> Authors { get; set; } = _ => ("Autor", null);

    public Task<PlayerReview?> GetAsync(Guid playerProfileId, Guid authorProfileId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Items.FirstOrDefault(r => r.PlayerProfileId == playerProfileId && r.AuthorProfileId == authorProfileId));

    public Task UpsertAsync(PlayerReview review, CancellationToken cancellationToken = default)
    {
        int index = this.Items.FindIndex(r => r.PlayerProfileId == review.PlayerProfileId && r.AuthorProfileId == review.AuthorProfileId);
        if (index < 0)
        {
            this.Items.Add(review);
        }
        else
        {
            this.Items[index] = this.Items[index] with
            {
                Rating = review.Rating,
                Comment = review.Comment,
                UpdatedAt = review.UpdatedAt,
            };
        }

        return Task.CompletedTask;
    }

    public Task<bool> DeleteAsync(Guid playerProfileId, Guid authorProfileId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Items.RemoveAll(r => r.PlayerProfileId == playerProfileId && r.AuthorProfileId == authorProfileId) > 0);

    public Task<PagedResult<PlayerReviewItem>> GetForPlayerAsync(
        Guid playerProfileId,
        int skip,
        int take,
        CancellationToken cancellationToken = default)
    {
        List<PlayerReview> all = this.Items
            .Where(r => r.PlayerProfileId == playerProfileId)
            .OrderByDescending(r => r.CreatedAt)
            .ToList();
        List<PlayerReviewItem> page = all.Skip(skip).Take(take).Select(r =>
        {
            (string name, Guid? image) = this.Authors(r.AuthorProfileId);
            return new PlayerReviewItem(r.AuthorProfileId, name, image, r.Rating, r.Comment, r.CreatedAt, r.UpdatedAt);
        }).ToList();
        return Task.FromResult(new PagedResult<PlayerReviewItem>(page, all.Count));
    }

    public Task<IReadOnlyDictionary<Guid, RatingSummary>> GetSummariesAsync(
        IReadOnlyCollection<Guid> playerProfileIds,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<Guid, RatingSummary> result = this.Items
            .Where(r => playerProfileIds.Contains(r.PlayerProfileId))
            .GroupBy(r => r.PlayerProfileId)
            .ToDictionary(g => g.Key, g => new RatingSummary(g.Average(r => (double)r.Rating), g.Count()));
        return Task.FromResult(result);
    }
}

/// <summary>
///     In-memory service reviews: one per order; an update keeps the original ID and creation time.
/// </summary>
internal sealed class FakeServiceReviewRepository : IServiceReviewRepository
{
    public List<ServiceReview> Items { get; } = [];

    public Task<ServiceReview?> GetByOrderAsync(Guid orderId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Items.FirstOrDefault(r => r.OrderId == orderId));

    public Task UpsertAsync(ServiceReview review, CancellationToken cancellationToken = default)
    {
        int index = this.Items.FindIndex(r => r.OrderId == review.OrderId);
        if (index < 0)
        {
            this.Items.Add(review);
        }
        else
        {
            this.Items[index] = this.Items[index] with { Rating = review.Rating, Comment = review.Comment, UpdatedAt = review.UpdatedAt };
        }

        return Task.CompletedTask;
    }

    public Task<bool> DeleteByOrderAsync(Guid orderId, CancellationToken cancellationToken = default) =>
        Task.FromResult(this.Items.RemoveAll(r => r.OrderId == orderId) > 0);

    public Task<PagedResult<ServiceReviewItem>> GetForPlayerAsync(Guid playerProfileId, int skip, int take, CancellationToken cancellationToken = default)
    {
        List<ServiceReview> all = [.. this.Items.Where(r => r.PlayerProfileId == playerProfileId).OrderByDescending(r => r.CreatedAt)];
        return Task.FromResult(new PagedResult<ServiceReviewItem>(
            [
                .. all.Skip(skip).Take(take).Select(r => new ServiceReviewItem(
                    r.OrderId, r.ServiceId, r.ServiceName, r.AuthorProfileId, "Autor", null, r.Rating, r.Comment, r.CreatedAt, r.UpdatedAt)),
            ],
            all.Count));
    }

    public Task<IReadOnlyDictionary<Guid, RatingSummary>> GetSummariesAsync(IReadOnlyCollection<Guid> serviceIds, CancellationToken cancellationToken = default)
    {
        IReadOnlyDictionary<Guid, RatingSummary> result = this.Items
            .Where(r => serviceIds.Contains(r.ServiceId))
            .GroupBy(r => r.ServiceId)
            .ToDictionary(g => g.Key, g => new RatingSummary(g.Average(r => (double)r.Rating), g.Count()));
        return Task.FromResult(result);
    }

    public Task<IReadOnlySet<Guid>> GetReviewedOrderIdsAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlySet<Guid>>(this.Items.Select(r => r.OrderId).Where(orderIds.Contains).ToHashSet());
}

internal sealed class FakeClientAddress : IClientAddressAccessor
{
    public string? ClientAddress { get; set; } = "203.0.113.5";
}

/// <summary>
///     Counts attempts per key and never forgets them (window expiry is covered by the in-memory limiter's own tests).
/// </summary>
internal sealed class FakeAttemptLimiter : IAttemptLimiter
{
    public Dictionary<string, int> Counts { get; } = [];

    public AttemptDecision TryAcquire(string key, RateLimitRule rule)
    {
        int count = this.Counts.GetValueOrDefault(key) + 1;
        this.Counts[key] = count;
        return count <= rule.PermitLimit ? AttemptDecision.Allowed : AttemptDecision.Rejected(rule.Window);
    }
}
