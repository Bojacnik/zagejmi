using System;
using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using Zagejmi.Api.Services;
using Zagejmi.Application.Auth.RateLimiting;
using Zagejmi.Infrastructure.Extensions;

namespace Zagejmi.Api.Extensions;

/// <summary>
///     Client IP detection behind the reverse proxy and the rate limits on sign-in and registration.
/// </summary>
public static class ZagejmiRateLimitingExtensions
{
    /// <summary>
    ///     The HTTP rate limiting policy of <c>POST /api/v1/user/login</c>.
    /// </summary>
    public const string LoginPolicy = "auth-login";

    /// <summary>
    ///     The HTTP rate limiting policy of <c>POST /api/v1/user</c>.
    /// </summary>
    public const string RegistrationPolicy = "auth-registration";

    /// <summary>
    ///     Trusts <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> only from loopback and from the networks in
    ///     <c>ForwardedHeaders:KnownNetworks</c> (CIDR, e.g. the Docker network the host Caddy connects through), and only
    ///     the last hop, which the proxy wrote. A client cannot pick its own address by sending the header itself.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddZagejmiForwardedHeaders(this IServiceCollection services, IConfiguration configuration)
    {
        string[] knownNetworks = configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [];

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            foreach (string network in knownNetworks)
            {
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
            }
        });

        return services;
    }

    /// <summary>
    ///     Adds the limits on sign-in, registration and verification emails: inside the handlers (for the API and the
    ///     Blazor pages alike) and, for the API, also as HTTP rate limiting policies per client IP address that reject
    ///     floods before the request reaches a handler.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddZagejmiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddZagejmiAuthRateLimiting(configuration);
        services.AddScoped<ClientAddressAccessor>();
        services.AddScoped<IClientAddressAccessor>(sp => sp.GetRequiredService<ClientAddressAccessor>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<CircuitHandler, ClientAddressCircuitHandler>());

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginPolicy, context => PerClientAddress(context, o => o.LoginPerClientAddress));
            options.AddPolicy(
                RegistrationPolicy,
                context => PerClientAddress(context, o => o.RegistrationPerClientAddress));
            options.OnRejected = async (context, cancellationToken) =>
            {
                TimeSpan? retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan value)
                    ? value
                    : null;
                if (retryAfter is { } wait)
                {
                    SetRetryAfter(context.HttpContext.Response, wait);
                }

                string message = retryAfter is { } known
                    ? $"Příliš mnoho požadavků. Zkuste to znovu za {AuthRateLimiter.FormatRetryAfter(known)}."
                    : "Příliš mnoho požadavků. Zkuste to znovu později.";
                await context.HttpContext.Response.WriteAsJsonAsync(
                    new { code = "RateLimit.TooManyRequests", errors = new[] { message } },
                    cancellationToken);
            };
        });

        return services;
    }

    /// <summary>
    ///     Sets the <c>Retry-After</c> header in whole seconds, rounded up.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <param name="retryAfter">How long to wait.</param>
    public static void SetRetryAfter(HttpResponse response, TimeSpan retryAfter)
    {
        ArgumentNullException.ThrowIfNull(response);
        int seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
    }

    private static RateLimitPartition<string> PerClientAddress(
        HttpContext context,
        Func<AuthRateLimitOptions, RateLimitRule> pickRule)
    {
        IPAddress? address = context.Connection.RemoteIpAddress;
        RateLimitRule rule = pickRule(context.RequestServices.GetRequiredService<IOptions<AuthRateLimitOptions>>().Value);
        if (address is null || rule.PermitLimit <= 0 || rule.Window <= TimeSpan.Zero)
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }

        return RateLimitPartition.GetFixedWindowLimiter(
            address.ToString(),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rule.PermitLimit,
                Window = rule.Window,
                QueueLimit = 0,
            });
    }
}
