using System;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

using Zagejmi.Api.Services;
using Zagejmi.Application.Auth.Tokens;
using Zagejmi.Application.Auth.Users.Abstractions;

namespace Zagejmi.Api.Extensions;

/// <summary>
///     Provides extension methods for configuring Zagejmi authentication.
/// </summary>
public static class AuthenticationServiceCollectionExtensions
{
    /// <summary>
    ///     Builds the rules every access token must pass: our signature, issuer and audience, and not expired. The API
    ///     (bearer tokens) and the Blazor circuit (<see cref="AccessTokenValidator" />) use the same rules.
    /// </summary>
    /// <param name="configuration">The configuration with the <c>Jwt</c> section.</param>
    /// <returns>The validation parameters.</returns>
    public static TokenValidationParameters CreateTokenValidationParameters(IConfiguration configuration)
    {
        return new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidIssuer = configuration["Jwt:Issuer"],
            ValidAudience = configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(configuration["Jwt:Key"]!)),
        };
    }

    /// <summary>
    ///     Configures JWT authentication for the Zagejmi application using the provided configuration settings.
    /// </summary>
    /// <param name="services">Service collection to which authentication services will be added.</param>
    /// <param name="configuration">The configuration settings for JWT authentication.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddZagejmiAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddScoped<AccessTokenValidator>();

        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.TokenValidationParameters = CreateTokenValidationParameters(configuration);
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        string? jti = context.Principal?.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
                        if (string.IsNullOrWhiteSpace(jti))
                        {
                            context.Fail("Token is missing jti claim.");
                            return;
                        }

                        IAccessTokenRevocations revocations = context.HttpContext.RequestServices
                            .GetRequiredService<IAccessTokenRevocations>();

                        if (await revocations.IsRevokedAsync(jti, context.HttpContext.RequestAborted))
                        {
                            context.Fail("Token has been revoked.");
                            return;
                        }

                        // The subject is mapped to another claim name, unless the mapping is turned off.
                        string? subject = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                                          ?? context.Principal?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
                        IUserRepository users = context.HttpContext.RequestServices.GetRequiredService<IUserRepository>();
                        if (!Guid.TryParse(subject, out Guid userId)
                            || !await users.ExistsAsync(userId, context.HttpContext.RequestAborted))
                        {
                            context.Fail("The user no longer exists.");
                        }
                    },
                };
            });

        return services;
    }
}
