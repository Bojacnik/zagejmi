using System.Threading;
using System.Threading.Tasks;

using Xunit;

using Zagejmi.Application.Auth.Users.LoginUser;
using Zagejmi.Domain.Auth;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

public sealed class LoginPasswordUpgradeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Successful_login_with_a_legacy_hash_rehashes_and_saves_it()
    {
        TestWorld world = new();
        (User user, _) = world.AddUser("jana", verified: true);
        user.AuthCredentials.PasswordHash = "legacy:heslo123";
        FakeAccessTokens tokens = new();
        LoginUserHandler handler = new(world.Users, new FakePasswordHasher(), tokens, world.RateLimiter);

        Result<LoginUserResult> result = await handler.Handle(
            new LoginUserCommand { UserIdentifier = "jana", Password = "heslo123" },
            Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal("hash:heslo123", user.AuthCredentials.PasswordHash);
        Assert.Equal(1, world.Users.Updates);
    }

    [Fact]
    public async Task Wrong_password_never_upgrades_a_legacy_hash()
    {
        TestWorld world = new();
        (User user, _) = world.AddUser("jana", verified: true);
        user.AuthCredentials.PasswordHash = "legacy:heslo123";
        FakeAccessTokens tokens = new();
        LoginUserHandler handler = new(world.Users, new FakePasswordHasher(), tokens, world.RateLimiter);

        Result<LoginUserResult> result = await handler.Handle(
            new LoginUserCommand { UserIdentifier = "jana", Password = "spatne" },
            Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal("legacy:heslo123", user.AuthCredentials.PasswordHash);
        Assert.Equal(0, world.Users.Updates);
    }

    [Theory]
    [InlineData("jana")]
    [InlineData("nikdo")]
    public async Task Failed_login_costs_one_hash_whether_or_not_the_account_exists(string identifier)
    {
        TestWorld world = new();
        world.AddUser("jana", verified: true);
        FakePasswordHasher hasher = new();
        LoginUserHandler handler = new(world.Users, hasher, new FakeAccessTokens(), world.RateLimiter);

        Result<LoginUserResult> result = await handler.Handle(
            new LoginUserCommand { UserIdentifier = identifier, Password = "spatne" },
            Ct);

        Assert.Equal("User.InvalidCredentials", result.Error?.Code);
        Assert.Equal(1, hasher.Computations);
    }

    [Fact]
    public async Task Login_with_a_current_hash_does_not_rewrite_it()
    {
        TestWorld world = new();
        world.AddUser("jana", verified: true);
        FakeAccessTokens tokens = new();
        LoginUserHandler handler = new(world.Users, new FakePasswordHasher(), tokens, world.RateLimiter);

        Result<LoginUserResult> result = await handler.Handle(
            new LoginUserCommand { UserIdentifier = "jana", Password = "heslo123" },
            Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, world.Users.Updates);
    }
}
