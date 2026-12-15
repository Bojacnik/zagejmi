using System;
using System.Threading;
using System.Threading.Tasks;

using Xunit;

using Zagejmi.Application.Auth.Users.LogoutUser;
using Zagejmi.Shared;

namespace Zagejmi.Application.Tests;

public sealed class LogoutUserTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Logout_revokes_the_access_token_until_it_expires()
    {
        FakeAccessTokenRevocations revocations = new();
        LogoutUserHandler handler = new(revocations);
        Guid userId = Guid.CreateVersion7();
        DateTimeOffset expiresAt = DateTimeOffset.UtcNow.AddMinutes(30);

        Result result = await handler.Handle(new LogoutUserCommand(userId, "jti-1", expiresAt), Ct);

        Assert.True(result.IsSuccess);
        FakeAccessTokenRevocations.Entry revoked = Assert.Single(revocations.Revoked);
        Assert.Equal("jti-1", revoked.JwtId);
        Assert.Equal(userId, revoked.UserId);
        Assert.Equal(expiresAt, revoked.ExpiresAt);
        Assert.True(await revocations.IsRevokedAsync("jti-1", Ct));
    }

    [Fact]
    public async Task Logout_without_a_token_id_is_rejected_and_revokes_nothing()
    {
        FakeAccessTokenRevocations revocations = new();
        LogoutUserHandler handler = new(revocations);

        Result result = await handler.Handle(
            new LogoutUserCommand(Guid.CreateVersion7(), " ", DateTimeOffset.UtcNow.AddMinutes(30)),
            Ct);

        Assert.True(result.IsFailure);
        Assert.Empty(revocations.Revoked);
    }
}
