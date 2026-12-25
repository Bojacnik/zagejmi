using System;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Xunit;

using Zagejmi.Api.Controllers;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Domain.Auth;

namespace Zagejmi.Api.Tests;

public sealed class RateLimitingApiTests
{
    private const string Caddy = "127.0.0.1";
    private const string LoginPath = "/api/v1/user/login";
    private const string RegisterPath = "/api/v1/user";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Login_returns_429_with_Retry_After_once_a_client_address_uses_up_its_limit()
    {
        await using ApiFactory factory = new(("RateLimiting:LoginPerClientAddress:PermitLimit", "2"));

        Assert.Equal(400, (await Login(factory, Caddy, "203.0.113.5", string.Empty)).Response.StatusCode);
        Assert.Equal(400, (await Login(factory, Caddy, "203.0.113.5", string.Empty)).Response.StatusCode);
        HttpContext blocked = await Login(factory, Caddy, "203.0.113.5", string.Empty);

        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.Response.StatusCode);
        Assert.True(int.Parse(blocked.Response.Headers.RetryAfter.ToString(), System.Globalization.CultureInfo.InvariantCulture) > 0);
        using JsonDocument body = await ReadJson(blocked);
        Assert.Contains("Zkuste to znovu", body.RootElement.GetProperty("errors")[0].GetString(), StringComparison.Ordinal);

        // Another client behind the same proxy has its own limit.
        Assert.Equal(400, (await Login(factory, Caddy, "203.0.113.6", string.Empty)).Response.StatusCode);
    }

    [Fact]
    public async Task X_Forwarded_For_from_an_untrusted_peer_is_ignored()
    {
        await using ApiFactory factory = new(("RateLimiting:LoginPerClientAddress:PermitLimit", "2"));

        await Login(factory, "198.51.100.1", "203.0.113.1", string.Empty);
        await Login(factory, "198.51.100.1", "203.0.113.2", string.Empty);
        HttpContext spoofed = await Login(factory, "198.51.100.1", "203.0.113.3", string.Empty);

        Assert.Equal(StatusCodes.Status429TooManyRequests, spoofed.Response.StatusCode);
    }

    [Fact]
    public async Task Login_returns_429_with_Retry_After_once_an_identifier_uses_up_its_limit_from_any_address()
    {
        await using ApiFactory factory = new(("RateLimiting:LoginPerIdentifier:PermitLimit", "2"));

        Assert.Equal(400, (await Login(factory, Caddy, "203.0.113.1", "jana")).Response.StatusCode);
        Assert.Equal(400, (await Login(factory, Caddy, "203.0.113.2", "jana")).Response.StatusCode);
        HttpContext blocked = await Login(factory, Caddy, "203.0.113.3", "JANA");

        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.Response.StatusCode);

        // The window is a minute, less the time the requests above took.
        Assert.True(blocked.Response.Headers.RetryAfter.ToString() is "59" or "60");
        using JsonDocument body = await ReadJson(blocked);
        Assert.Equal("User.TooManyLoginAttempts", body.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Registration_returns_429_once_a_client_address_uses_up_its_limit()
    {
        await using ApiFactory factory = new(("RateLimiting:RegistrationPerClientAddress:PermitLimit", "1"));

        Assert.Equal(400, (await Register(factory, "203.0.113.5")).Response.StatusCode);
        HttpContext blocked = await Register(factory, "203.0.113.5");

        Assert.Equal(StatusCodes.Status429TooManyRequests, blocked.Response.StatusCode);
        Assert.False(string.IsNullOrEmpty(blocked.Response.Headers.RetryAfter.ToString()));
    }

    private static Task<HttpContext> Login(ApiFactory factory, string peer, string forwardedFor, string identifier)
    {
        return Post(factory, LoginPath, peer, forwardedFor, new { userIdentifier = identifier, password = "spatne-heslo" });
    }

    private static Task<HttpContext> Register(ApiFactory factory, string forwardedFor)
    {
        // Too short a user name: a validation error that never reaches the database.
        return Post(
            factory,
            RegisterPath,
            Caddy,
            forwardedFor,
            new { userName = "ab", email = "ab@example.test", password = "heslo123", gender = "Female" });
    }

    private static Task<HttpContext> Post(ApiFactory factory, string path, string peer, string forwardedFor, object body)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(body);
        return factory.Server.SendAsync(
            context =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
                context.Request.Method = HttpMethods.Post;
                context.Request.Path = path;
                context.Request.ContentType = "application/json";
                context.Request.Headers["X-Forwarded-For"] = forwardedFor;
                context.Request.Body = new MemoryStream(json);
                context.Request.ContentLength = json.Length;
            },
            Ct);
    }

    private static async Task<JsonDocument> ReadJson(HttpContext context)
    {
        return await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: Ct);
    }

    /// <summary>
    ///     The real application with hosted services removed and users kept in memory (no database needed).
    /// </summary>
    private sealed class ApiFactory : WebApplicationFactory<UserController>
    {
        private readonly (string Key, string Value)[] settings;

        public ApiFactory(params (string Key, string Value)[] settings)
        {
            this.settings = settings;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            foreach ((string key, string value) in this.settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<IUserRepository>();
                services.AddSingleton<IUserRepository, NoUsers>();
            });
        }
    }

    private sealed class NoUsers : IUserRepository
    {
        public Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<User?>(null);
        }

        public Task<Guid> AddAsync(User entity, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task UpdateAsync(User entity, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task RemoveAsync(Guid entityId, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public Task<bool> IsUserNameOrEmailTakenAsync(string userName, string email, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(false);
        }

        public Task<User?> GetByUserNameOrEmailAsync(string userNameOrEmail, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<User?>(null);
        }

        public Task<bool> TryClaimSignUpBonusAsync(Guid userId, string canonicalEmail, CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }
    }
}
