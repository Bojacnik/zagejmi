using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Zagejmi.Api.Services;
using Zagejmi.Application.Auth.Tokens;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Domain.Auth;

namespace Zagejmi.Api.Tests;

/// <summary>
///     Issues test JWTs signed like the real ones (or deliberately not), and the matching configuration.
/// </summary>
internal static class TestJwt
{
    public const string Key = "test-signing-key-that-is-long-enough-for-hmac-sha256!";
    public const string Issuer = "zagejmi-test";
    public const string Audience = "zagejmi-test-clients";

    public static Dictionary<string, string?> Settings { get; } = new()
    {
        ["Jwt:Key"] = Key,
        ["Jwt:Issuer"] = Issuer,
        ["Jwt:Audience"] = Audience,
    };

    public static IConfiguration Configuration { get; } =
        new ConfigurationBuilder().AddInMemoryCollection(Settings).Build();

    public static string Create(
        Guid userId,
        string jwtId,
        DateTime? expires = null,
        string key = Key,
        string issuer = Issuer)
    {
        DateTime expiresAt = expires ?? DateTime.UtcNow.AddMinutes(30);
        SecurityTokenDescriptor descriptor = new()
        {
            Issuer = issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim(JwtRegisteredClaimNames.UniqueName, "jana"),
                new Claim(JwtRegisteredClaimNames.Email, "jana@example.test"),
                new Claim(JwtRegisteredClaimNames.Jti, jwtId),
            ]),
            NotBefore = expiresAt.AddHours(-2),
            IssuedAt = expiresAt.AddHours(-2),
            Expires = expiresAt,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
                SecurityAlgorithms.HmacSha256),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    /// <summary>
    ///     Changes the payload (another user) but keeps the original signature, as a forged token would.
    /// </summary>
    public static string WithForeignPayload(string token, Guid otherUserId)
    {
        string[] parts = token.Split('.');
        string forged = Create(otherUserId, "forged", key: "some-other-key-that-is-long-enough-for-hmac-sha256");
        return $"{parts[0]}.{forged.Split('.')[1]}.{parts[2]}";
    }

    public static AccessTokenValidator Validator(IAccessTokenRevocations revocations, IUserRepository? users = null)
    {
        return new AccessTokenValidator(Configuration, revocations, users ?? new FakeUsers());
    }
}

internal sealed class InMemoryRevocations : IAccessTokenRevocations
{
    private readonly Dictionary<string, (Guid UserId, DateTimeOffset ExpiresAt)> revoked = [];

    public IReadOnlyDictionary<string, (Guid UserId, DateTimeOffset ExpiresAt)> Revoked => this.revoked;

    public Task RevokeAsync(
        Guid userId,
        string jwtId,
        DateTimeOffset expiresAt,
        string reason,
        CancellationToken cancellationToken = default)
    {
        lock (this.revoked)
        {
            this.revoked[jwtId] = (userId, expiresAt);
        }

        return Task.CompletedTask;
    }

    public Task<bool> IsRevokedAsync(string jwtId, CancellationToken cancellationToken = default)
    {
        lock (this.revoked)
        {
            return Task.FromResult(this.revoked.ContainsKey(jwtId));
        }
    }
}

/// <summary>
///     Nobody can be found by name, but every token belongs to an existing user until they are deleted.
/// </summary>
internal sealed class FakeUsers : IUserRepository
{
    public Task<int> HidePlainBonusClaimsAsync(CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException();
    }

    public HashSet<Guid> Deleted { get; } = [];

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(!this.Deleted.Contains(id));
    }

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

internal sealed class InMemoryTokenStorage : IAccessTokenStorage
{
    public string? AccessToken { get; set; }

    public int Deletions { get; private set; }

    public Task<string?> GetAsync()
    {
        return Task.FromResult(this.AccessToken);
    }

    public Task SetAsync(string accessToken)
    {
        this.AccessToken = accessToken;
        return Task.CompletedTask;
    }

    public Task DeleteAsync()
    {
        this.AccessToken = null;
        this.Deletions++;
        return Task.CompletedTask;
    }
}
