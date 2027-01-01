using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Xunit;

using Zagejmi.Application.Auth.Users.CreateUser;
using Zagejmi.Domain.Auth;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

/// <summary>
///     Banning an account: who may do it, what goes away and what stays.
/// </summary>
public sealed class AccountBanTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Banned_mailbox_cannot_register()
    {
        TestWorld world = new();
        world.AddUser("petr", verified: true);
        world.Bans.Mailboxes.Add("jana@gmail.com");

        ErrorDetail banned = (await Register(world, "nova", "ja.na+nova@gmail.com")).Error!;
        ErrorDetail taken = (await Register(world, "nova", "petr@example.test")).Error!;

        Assert.Equal(("User.AlreadyExists", taken.Message), (banned.Code, banned.Message));
        Assert.Single(world.Users.Items);
        Assert.Single(world.Profiles.Customers);
        Assert.Empty(world.Email.Sent);
    }

    private static Task<Result<System.Guid>> Register(TestWorld world, string userName, string email) =>
        new CreateUserHandler(world.Users, world.Bans, new FakePasswordHasher(), world.Profiles, world.Mailer, world.RateLimiter)
            .Handle(
                new CreateUserCommand { UserName = userName, Email = email, Password = "heslo123", Gender = Gender.Female },
                Ct);
}
