using System;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Components.Authorization;

using Xunit;

using Zagejmi.Api.Services;
using Zagejmi.Application.Auth.Users.LogoutUser;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The Blazor circuit's view of the signed-in user: it must trust a stored token only when the API would.
/// </summary>
public sealed class JwtAuthenticationStateProviderTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly InMemoryRevocations revocations = new();
    private readonly FakeUsers users = new();
    private readonly InMemoryTokenStorage storage = new();
    private readonly JwtAuthenticationStateProvider provider;

    public JwtAuthenticationStateProviderTests()
    {
        this.provider = new JwtAuthenticationStateProvider(
            this.storage,
            TestJwt.Validator(this.revocations, this.users),
            new LogoutUserHandler(this.revocations));
    }

    public void Dispose()
    {
        this.provider.Dispose();
    }

    [Fact]
    public async Task A_valid_stored_token_signs_the_user_in()
    {
        Guid userId = Guid.CreateVersion7();
        this.storage.AccessToken = TestJwt.Create(userId, "jti-valid");

        AuthenticationState state = await this.provider.GetAuthenticationStateAsync();

        Assert.True(state.User.Identity?.IsAuthenticated);
        Assert.Equal(userId.ToString(), state.User.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        Assert.Equal("jana", state.User.FindFirst(ClaimTypes.Name)?.Value);
    }

    [Fact]
    public async Task A_token_with_a_forged_payload_is_rejected_and_forgotten()
    {
        string genuine = TestJwt.Create(Guid.CreateVersion7(), "jti-a");
        this.storage.AccessToken = TestJwt.WithForeignPayload(genuine, Guid.CreateVersion7());

        AuthenticationState state = await this.provider.GetAuthenticationStateAsync();

        Assert.False(state.User.Identity?.IsAuthenticated);
        Assert.Null(this.storage.AccessToken);
    }

    [Fact]
    public async Task A_token_signed_with_another_key_is_rejected()
    {
        this.storage.AccessToken = TestJwt.Create(
            Guid.CreateVersion7(),
            "jti-b",
            key: "attacker-chosen-key-that-is-long-enough-for-hmac-sha256");

        AuthenticationState state = await this.provider.GetAuthenticationStateAsync();

        Assert.False(state.User.Identity?.IsAuthenticated);
    }

    [Fact]
    public async Task A_token_from_another_issuer_is_rejected()
    {
        this.storage.AccessToken = TestJwt.Create(Guid.CreateVersion7(), "jti-c", issuer: "someone-else");

        AuthenticationState state = await this.provider.GetAuthenticationStateAsync();

        Assert.False(state.User.Identity?.IsAuthenticated);
    }

    [Fact]
    public async Task An_expired_token_is_rejected()
    {
        this.storage.AccessToken = TestJwt.Create(Guid.CreateVersion7(), "jti-d", DateTime.UtcNow.AddMinutes(-10));

        AuthenticationState state = await this.provider.GetAuthenticationStateAsync();

        Assert.False(state.User.Identity?.IsAuthenticated);
    }

    [Fact]
    public async Task A_revoked_token_is_rejected()
    {
        Guid userId = Guid.CreateVersion7();
        this.storage.AccessToken = TestJwt.Create(userId, "jti-revoked");
        await this.revocations.RevokeAsync(userId, "jti-revoked", DateTimeOffset.UtcNow.AddMinutes(30), "test", Ct);

        AuthenticationState state = await this.provider.GetAuthenticationStateAsync();

        Assert.False(state.User.Identity?.IsAuthenticated);
        Assert.Null(this.storage.AccessToken);
    }

    [Fact]
    public async Task Open_page_signs_out_when_the_user_is_deleted()
    {
        Guid userId = Guid.CreateVersion7();
        this.storage.AccessToken = TestJwt.Create(userId, "jti-deleted");
        Assert.True((await this.provider.GetAuthenticationStateAsync()).User.Identity?.IsAuthenticated);
        Assert.True(await this.provider.RevalidateAsync(Ct));

        this.users.Deleted.Add(userId);

        Assert.False(await this.provider.RevalidateAsync(Ct));
        Assert.False((await this.provider.GetAuthenticationStateAsync()).User.Identity?.IsAuthenticated);
    }

    [Fact]
    public async Task Signing_out_revokes_the_token_on_the_server_and_forgets_it()
    {
        Guid userId = Guid.CreateVersion7();
        string token = TestJwt.Create(userId, "jti-signout");
        this.storage.AccessToken = token;

        await this.provider.SignOutAsync();

        Assert.True(await this.revocations.IsRevokedAsync("jti-signout", Ct));
        Assert.Equal(userId, this.revocations.Revoked["jti-signout"].UserId);
        Assert.Null(this.storage.AccessToken);

        // The same token put back (e.g. copied before logout) no longer signs anyone in.
        this.storage.AccessToken = token;
        AuthenticationState state = await this.provider.GetAuthenticationStateAsync();
        Assert.False(state.User.Identity?.IsAuthenticated);
    }

    [Fact]
    public async Task Signing_out_with_an_invalid_token_still_forgets_it()
    {
        this.storage.AccessToken = "not-a-jwt";

        await this.provider.SignOutAsync();

        Assert.Null(this.storage.AccessToken);
        Assert.Empty(this.revocations.Revoked);
    }

    [Fact]
    public async Task An_open_circuit_is_signed_out_once_its_token_is_revoked_elsewhere()
    {
        Guid userId = Guid.CreateVersion7();
        this.storage.AccessToken = TestJwt.Create(userId, "jti-circuit");
        Assert.True((await this.provider.GetAuthenticationStateAsync()).User.Identity?.IsAuthenticated);

        Task<AuthenticationState>? published = null;
        this.provider.AuthenticationStateChanged += task => published = task;
        await this.revocations.RevokeAsync(userId, "jti-circuit", DateTimeOffset.UtcNow.AddMinutes(30), "test", Ct);

        bool stillValid = await this.provider.RevalidateAsync(Ct);

        Assert.False(stillValid);
        Assert.NotNull(published);
        Assert.False((await published).User.Identity?.IsAuthenticated);
    }

    [Fact]
    public async Task Revalidation_keeps_a_valid_circuit_signed_in()
    {
        this.storage.AccessToken = TestJwt.Create(Guid.CreateVersion7(), "jti-ok");
        await this.provider.GetAuthenticationStateAsync();

        Task<AuthenticationState>? published = null;
        this.provider.AuthenticationStateChanged += task => published = task;

        Assert.True(await this.provider.RevalidateAsync(Ct));
        Assert.Null(published);
    }
}
