using System;
using System.Threading;
using System.Threading.Tasks;

using Xunit;

using Zagejmi.Application.Auth.RateLimiting;
using Zagejmi.Application.Auth.Users.CreateUser;
using Zagejmi.Application.Auth.Users.EmailVerification;
using Zagejmi.Application.Auth.Users.LoginUser;
using Zagejmi.Application.Auth.Users.ResendVerificationEmail;
using Zagejmi.Domain.Auth;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

/// <summary>
///     The Blazor pages (Login.razor, Register.razor) call these handlers directly, without the HTTP rate limiter, so the
///     limits must hold at the handler level.
/// </summary>
public sealed class AuthRateLimitingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_is_blocked_after_the_limit_for_one_identifier_even_with_the_right_password()
    {
        TestWorld world = new();
        world.AddUser("jana", verified: true);
        world.RateLimitOptions.LoginPerIdentifier = new RateLimitRule { PermitLimit = 3, Window = TimeSpan.FromMinutes(1) };
        LoginUserHandler handler = NewLoginHandler(world);

        // Case and surrounding spaces do not make a new identifier.
        foreach (string identifier in new[] { "jana", "JANA", " Jana " })
        {
            Result<LoginUserResult> wrong = await handler.Handle(
                new LoginUserCommand { UserIdentifier = identifier, Password = "spatne" },
                Ct);
            Assert.Equal("User.InvalidCredentials", wrong.Error!.Code);
        }

        Result<LoginUserResult> blocked = await handler.Handle(
            new LoginUserCommand { UserIdentifier = "jana", Password = "heslo123" },
            Ct);

        Assert.True(blocked.IsFailure);
        Assert.Equal(ErrorType.TooManyRequests, blocked.Error!.Type);
        Assert.Equal(AuthRateLimiter.TooManyLoginAttemptsCode, blocked.Error.Code);
        Assert.Equal(TimeSpan.FromMinutes(1), blocked.Error.RetryAfter);
        Assert.Contains("Zkus to znovu za 1 min", blocked.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Login_limit_for_one_identifier_does_not_block_other_users()
    {
        TestWorld world = new();
        world.AddUser("jana", verified: true);
        world.AddUser("pepa", verified: true);
        world.RateLimitOptions.LoginPerIdentifier = new RateLimitRule { PermitLimit = 1, Window = TimeSpan.FromMinutes(1) };
        LoginUserHandler handler = NewLoginHandler(world);

        await handler.Handle(new LoginUserCommand { UserIdentifier = "jana", Password = "spatne" }, Ct);
        Result<LoginUserResult> other = await handler.Handle(
            new LoginUserCommand { UserIdentifier = "pepa", Password = "heslo123" },
            Ct);

        Assert.True(other.IsSuccess);
    }

    [Fact]
    public async Task Login_is_blocked_per_client_address_across_identifiers()
    {
        TestWorld world = new();
        world.AddUser("jana", verified: true);
        world.RateLimitOptions.LoginPerClientAddress = new RateLimitRule { PermitLimit = 2, Window = TimeSpan.FromMinutes(1) };
        LoginUserHandler handler = NewLoginHandler(world);

        await handler.Handle(new LoginUserCommand { UserIdentifier = "a", Password = "x" }, Ct);
        await handler.Handle(new LoginUserCommand { UserIdentifier = "b", Password = "x" }, Ct);
        Result<LoginUserResult> blocked = await handler.Handle(
            new LoginUserCommand { UserIdentifier = "jana", Password = "heslo123" },
            Ct);

        Assert.Equal(ErrorType.TooManyRequests, blocked.Error!.Type);

        // Another address is not affected.
        world.ClientAddress.ClientAddress = "198.51.100.7";
        Result<LoginUserResult> otherAddress = await handler.Handle(
            new LoginUserCommand { UserIdentifier = "jana", Password = "heslo123" },
            Ct);
        Assert.True(otherAddress.IsSuccess);
    }

    [Fact]
    public async Task Registration_is_blocked_per_client_address_before_anything_is_created()
    {
        TestWorld world = new();
        world.RateLimitOptions.RegistrationPerClientAddress = new RateLimitRule { PermitLimit = 2, Window = TimeSpan.FromHours(1) };
        CreateUserHandler handler = NewCreateHandler(world);

        Assert.True((await handler.Handle(Registration("jana1"), Ct)).IsSuccess);
        Assert.True((await handler.Handle(Registration("jana2"), Ct)).IsSuccess);
        Result<Guid> blocked = await handler.Handle(Registration("jana3"), Ct);

        Assert.Equal(ErrorType.TooManyRequests, blocked.Error!.Type);
        Assert.Equal(TimeSpan.FromHours(1), blocked.Error.RetryAfter);
        Assert.Equal(2, world.Users.Items.Count);
        Assert.Equal(2, world.Email.Sent.Count);
    }

    [Fact]
    public async Task Registration_counts_against_the_verification_email_limit_of_the_address()
    {
        TestWorld world = new();
        world.RateLimitOptions.VerificationEmailPerAddress = new RateLimitRule { PermitLimit = 1, Window = TimeSpan.FromHours(1) };
        CreateUserHandler handler = NewCreateHandler(world);

        // The address was already flooded (e.g. by resends for an older, deleted account).
        Assert.True((await handler.Handle(Registration("jana1", "obet@example.test"), Ct)).IsSuccess);
        world.Users.Items.Clear();
        Result<Guid> blocked = await handler.Handle(Registration("jana2", "OBET@example.test"), Ct);

        Assert.Equal(ErrorType.TooManyRequests, blocked.Error!.Type);
        Assert.Empty(world.Users.Items);
        Assert.Single(world.Email.Sent);
    }

    [Fact]
    public async Task Resend_stops_mailing_an_address_after_its_limit_without_revealing_it()
    {
        TestWorld world = new();
        (User user, _) = world.AddUser("jana", verified: false);
        world.RateLimitOptions.VerificationEmailPerAddress = new RateLimitRule { PermitLimit = 2, Window = TimeSpan.FromHours(1) };
        ResendVerificationEmailHandler handler = NewResendHandler(world);

        for (int i = 0; i < 3; i++)
        {
            world.Clock.Advance(EmailVerificationMailer.ResendCooldown);
            Result result = await handler.Handle(new ResendVerificationEmailCommand("jana"), Ct);
            Assert.True(result.IsSuccess);
        }

        Assert.Equal(2, world.Email.Sent.Count);
        Assert.All(world.Email.Sent, mail => Assert.Equal(user.AuthCredentials.Email, mail.To));
    }

    [Fact]
    public async Task Resend_is_blocked_per_client_address()
    {
        TestWorld world = new();
        world.RateLimitOptions.VerificationEmailPerClientAddress = new RateLimitRule { PermitLimit = 1, Window = TimeSpan.FromHours(1) };
        ResendVerificationEmailHandler handler = NewResendHandler(world);

        Assert.True((await handler.Handle(new ResendVerificationEmailCommand("nikdo"), Ct)).IsSuccess);
        Result blocked = await handler.Handle(new ResendVerificationEmailCommand("nikdo"), Ct);

        Assert.Equal(ErrorType.TooManyRequests, blocked.Error!.Type);
    }

    [Fact]
    public async Task Without_a_known_client_address_only_the_identifier_limit_applies()
    {
        // A Blazor circuit whose address could not be read must not share one bucket with every other such circuit.
        TestWorld world = new();
        world.AddUser("jana", verified: true);
        world.ClientAddress.ClientAddress = null;
        world.RateLimitOptions.LoginPerClientAddress = new RateLimitRule { PermitLimit = 1, Window = TimeSpan.FromMinutes(1) };
        LoginUserHandler handler = NewLoginHandler(world);

        await handler.Handle(new LoginUserCommand { UserIdentifier = "a", Password = "x" }, Ct);
        Result<LoginUserResult> result = await handler.Handle(
            new LoginUserCommand { UserIdentifier = "jana", Password = "heslo123" },
            Ct);

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData(45, "45 s")]
    [InlineData(60, "1 min")]
    [InlineData(61, "2 min")]
    [InlineData(3600, "60 min")]
    public void Retry_after_is_written_in_czech(int seconds, string expected)
    {
        Assert.Equal(expected, AuthRateLimiter.FormatRetryAfter(TimeSpan.FromSeconds(seconds)));
    }

    private static CreateUserCommand Registration(string userName, string? email = null)
    {
        return new CreateUserCommand
        {
            UserName = userName,
            Email = email ?? $"{userName}@example.test",
            Password = "heslo123",
            Gender = Gender.Female,
        };
    }

    private static LoginUserHandler NewLoginHandler(TestWorld world)
    {
        FakeAccessTokens tokens = new();
        return new LoginUserHandler(world.Users, new FakePasswordHasher(), tokens, world.RateLimiter);
    }

    private static CreateUserHandler NewCreateHandler(TestWorld world)
    {
        return new CreateUserHandler(world.Users, world.Bans, new FakePasswordHasher(), world.Profiles, world.Mailer, world.RateLimiter);
    }

    private static ResendVerificationEmailHandler NewResendHandler(TestWorld world)
    {
        return new ResendVerificationEmailHandler(world.Users, world.Mailer, world.RateLimiter);
    }
}
