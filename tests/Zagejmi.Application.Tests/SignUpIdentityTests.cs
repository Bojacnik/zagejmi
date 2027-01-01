using System;
using System.Threading;
using System.Threading.Tasks;

using Xunit;

using Zagejmi.Application.Auth.Users;
using Zagejmi.Application.Auth.Users.CreateUser;
using Zagejmi.Application.Auth.Users.VerifyEmail;
using Zagejmi.Domain.Auth;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

/// <summary>
///     Registration identity rules (audit S-02) and one sign-up bonus per mailbox (audit S-05).
/// </summary>
public sealed class SignUpIdentityTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("obet@example.cz")]
    [InlineData("@jana")]
    public async Task A_user_name_with_an_at_sign_is_rejected(string userName)
    {
        TestWorld world = new();
        CreateUserHandler handler = new(world.Users, world.Bans, new FakePasswordHasher(), world.Profiles, world.Mailer, world.RateLimiter);

        Result<Guid> result = await handler.Handle(
            new CreateUserCommand { UserName = userName, Email = "utocnik@example.cz", Password = "heslo123", Gender = Gender.Male },
            Ct);

        Assert.Equal("User.UserNameInvalid", result.Error!.Code);
        Assert.Empty(world.Users.Items);
    }

    [Theory]
    [InlineData("Jana@Example.cz", "jana@example.cz")]
    [InlineData("  ja+bonus@seznam.cz ", "ja@seznam.cz")]
    [InlineData("j.a.n.a+1@gmail.com", "jana@gmail.com")]
    [InlineData("J.ana+x+y@GoogleMail.com", "jana@gmail.com")]
    [InlineData("j.ana@example.cz", "j.ana@example.cz")]
    [InlineData("a@b@gmail.com", "a@b@gmail.com")]
    public void Canonical_email_folds_case_plus_tags_and_gmail_dots(string email, string expected)
    {
        Assert.Equal(expected, CanonicalEmail.For(email));
    }

    [Fact]
    public async Task A_second_plus_tag_account_gets_no_sign_up_bonus()
    {
        TestWorld world = new();
        (User first, _) = world.AddUser("ja", verified: false, email: "ja+1@gmail.com");
        (User second, _) = world.AddUser("ja2", verified: false, email: "J.a+2@gmail.com");
        VerifyEmailHandler handler = NewVerifyHandler(world);

        Result<long> firstResult = await handler.Handle(
            new VerifyEmailCommand(first.Id, world.Mailer.IssueToken(first)),
            Ct);
        Result<long> secondResult = await handler.Handle(
            new VerifyEmailCommand(second.Id, world.Mailer.IssueToken(second)),
            Ct);
        Result<long> firstAgain = await handler.Handle(new VerifyEmailCommand(first.Id, "used"), Ct);

        Assert.Equal(50, firstResult.Value);
        Assert.Equal(0, secondResult.Value);
        Assert.NotNull(second.AuthCredentials.EmailVerifiedAt);
        Assert.Equal(50, firstAgain.Value);
        Assert.Single(world.Wallets.Posted);
    }

    private static VerifyEmailHandler NewVerifyHandler(TestWorld world)
    {
        return new VerifyEmailHandler(
            world.Users,
            world.Profiles,
            world.Mailer,
            world.GrantReward,
            world.Clock,
            world.WalletOptions);
    }
}
