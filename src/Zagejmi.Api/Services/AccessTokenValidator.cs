using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

using Zagejmi.Api.Extensions;
using Zagejmi.Application.Auth.Tokens;
using Zagejmi.Application.Auth.Users.Abstractions;

namespace Zagejmi.Api.Services;

/// <summary>
///     Checks an access token the way the API does: signature, issuer, audience, lifetime, the revocation list and
///     whether the user still exists.
///     The Blazor circuit uses it, because there the token comes from browser storage rather than through the
///     bearer-token middleware.
/// </summary>
public sealed class AccessTokenValidator
{
    private readonly TokenValidationParameters parameters;
    private readonly IAccessTokenRevocations revocations;
    private readonly IUserRepository userRepository;
    private readonly JsonWebTokenHandler handler = new() { MapInboundClaims = false };

    /// <summary>
    ///     Initializes a new instance of the <see cref="AccessTokenValidator" /> class.
    /// </summary>
    /// <param name="configuration">The configuration with the <c>Jwt</c> section.</param>
    /// <param name="revocations">The list of revoked access tokens.</param>
    /// <param name="userRepository">The user repository; a deleted user's tokens stop working at once.</param>
    public AccessTokenValidator(
        IConfiguration configuration,
        IAccessTokenRevocations revocations,
        IUserRepository userRepository)
    {
        this.parameters = AuthenticationServiceCollectionExtensions.CreateTokenValidationParameters(configuration);
        this.revocations = revocations;
        this.userRepository = userRepository;
    }

    /// <summary>
    ///     Validates an access token.
    /// </summary>
    /// <param name="token">The raw JWT.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>The token's contents when it may be trusted; otherwise <see langword="null" />.</returns>
    public async Task<ValidatedAccessToken?> ValidateAsync(string token, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        TokenValidationResult result = await this.handler.ValidateTokenAsync(token, this.parameters);
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt)
        {
            return null;
        }

        List<Claim> claims = jwt.Claims.ToList();
        string? jwtId = claims.FirstOrDefault(c => c.Type == JwtRegisteredClaimNames.Jti)?.Value;
        string? subject = claims.FirstOrDefault(c => c.Type == JwtRegisteredClaimNames.Sub)?.Value;
        if (string.IsNullOrWhiteSpace(jwtId) || !Guid.TryParse(subject, out Guid userId))
        {
            return null;
        }

        if (await this.revocations.IsRevokedAsync(jwtId, cancellationToken)
            || !await this.userRepository.ExistsAsync(userId, cancellationToken))
        {
            return null;
        }

        return new ValidatedAccessToken(userId, jwtId, new DateTimeOffset(jwt.ValidTo, TimeSpan.Zero), claims);
    }
}

/// <summary>
///     The contents of an access token that passed <see cref="AccessTokenValidator" />.
/// </summary>
/// <param name="UserId">The user the token was issued to (<c>sub</c>).</param>
/// <param name="JwtId">The token's ID (<c>jti</c>).</param>
/// <param name="ExpiresAt">The token's expiry (<c>exp</c>).</param>
/// <param name="Claims">All claims of the token, with their JWT names.</param>
public sealed record ValidatedAccessToken(
    Guid UserId,
    string JwtId,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<Claim> Claims);
