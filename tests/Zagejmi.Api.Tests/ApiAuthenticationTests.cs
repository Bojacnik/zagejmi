using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

using Zagejmi.Api.Controllers;
using Zagejmi.Api.Extensions;
using Zagejmi.Application.Auth.Tokens;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Auth.Users.LogoutUser;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The API's JWT bearer pipeline (as configured by AddZagejmiAuthentication) and the logout endpoint.
/// </summary>
public sealed class ApiAuthenticationTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly InMemoryRevocations revocations = new();
    private readonly FakeUsers users = new();
    private WebApplication? app;
    private HttpClient? client;

    private HttpClient Client => this.client!;

    public async ValueTask InitializeAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(TestJwt.Settings);
        builder.Services.AddZagejmiAuthentication(builder.Configuration);
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAccessTokenRevocations>(this.revocations);
        builder.Services.AddSingleton<IUserRepository>(this.users);
        builder.Services.AddScoped<LogoutUserHandler>();
        builder.Services.AddControllers().AddApplicationPart(typeof(UserSessionController).Assembly);

        this.app = builder.Build();
        this.app.UseAuthentication();
        this.app.UseAuthorization();
        this.app.MapGet("/probe", () => Results.Ok()).RequireAuthorization();
        this.app.MapControllers();
        await this.app.StartAsync(Ct);
        this.client = this.app.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        this.client?.Dispose();
        if (this.app is not null)
        {
            await this.app.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_valid_token_is_accepted()
    {
        string token = TestJwt.Create(Guid.CreateVersion7(), "jti-valid");

        Assert.Equal(HttpStatusCode.OK, await this.GetProbeAsync(token));
    }

    [Fact]
    public async Task A_revoked_token_is_rejected()
    {
        Guid userId = Guid.CreateVersion7();
        string token = TestJwt.Create(userId, "jti-revoked");
        await this.revocations.RevokeAsync(userId, "jti-revoked", DateTimeOffset.UtcNow.AddMinutes(30), "test", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, await this.GetProbeAsync(token));
    }

    [Fact]
    public async Task Token_of_a_deleted_user_is_refused()
    {
        Guid userId = Guid.CreateVersion7();
        string token = TestJwt.Create(userId, "jti-deleted");
        this.users.Deleted.Add(userId);

        Assert.Equal(HttpStatusCode.Unauthorized, await this.GetProbeAsync(token));
    }

    [Fact]
    public async Task A_token_with_a_forged_payload_is_rejected()
    {
        string token = TestJwt.WithForeignPayload(TestJwt.Create(Guid.CreateVersion7(), "jti-a"), Guid.CreateVersion7());

        Assert.Equal(HttpStatusCode.Unauthorized, await this.GetProbeAsync(token));
    }

    [Fact]
    public async Task Logout_revokes_the_token_it_was_called_with()
    {
        Guid userId = Guid.CreateVersion7();
        DateTime expires = DateTime.UtcNow.AddMinutes(30);
        string token = TestJwt.Create(userId, "jti-logout", expires);

        using HttpRequestMessage logout = new(HttpMethod.Post, "/api/v1/user/logout");
        logout.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await this.Client.SendAsync(logout, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        (Guid revokedFor, DateTimeOffset revokedUntil) = this.revocations.Revoked["jti-logout"];
        Assert.Equal(userId, revokedFor);
        Assert.Equal(new DateTimeOffset(expires).ToUnixTimeSeconds(), revokedUntil.ToUnixTimeSeconds());
        Assert.Equal(HttpStatusCode.Unauthorized, await this.GetProbeAsync(token));
    }

    [Fact]
    public async Task Logout_requires_a_valid_token()
    {
        using HttpResponseMessage response = await this.Client.PostAsync(new Uri("/api/v1/user/logout", UriKind.Relative), null, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(this.revocations.Revoked);
    }

    private async Task<HttpStatusCode> GetProbeAsync(string token)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, "/probe");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await this.Client.SendAsync(request, Ct);
        return response.StatusCode;
    }
}
