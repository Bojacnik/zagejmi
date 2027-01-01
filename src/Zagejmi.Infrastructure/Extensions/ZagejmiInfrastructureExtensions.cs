using System;
using System.Net.Http;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using Minio;

using Zagejmi.Application.Admin;
using Zagejmi.Application.Auth.Passwords;
using Zagejmi.Application.Auth.RateLimiting;
using Zagejmi.Application.Auth.Tokens;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Images;
using Zagejmi.Application.Images.Abstractions;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Application.Profiles.Reviews;
using Zagejmi.Application.Profiles.Reviews.Abstractions;
using Zagejmi.Application.Wallets;
using Zagejmi.Application.Wallets.Abstractions;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Application.Wallets.TopUps;
using Zagejmi.Infrastructure.Auth.AccessTokens.Repositories;
using Zagejmi.Infrastructure.Auth.Passwords;
using Zagejmi.Infrastructure.Auth.RateLimiting;
using Zagejmi.Infrastructure.Auth.Users;
using Zagejmi.Infrastructure.Auth.Users.Repositories;
using Zagejmi.Infrastructure.Images.Processing;
using Zagejmi.Infrastructure.Images.Repositories;
using Zagejmi.Infrastructure.Images.Storage;
using Zagejmi.Infrastructure.Payments;
using Zagejmi.Infrastructure.Profiles.Repositories;
using Zagejmi.Infrastructure.Wallets;
using Zagejmi.Infrastructure.Wallets.Repositories;

namespace Zagejmi.Infrastructure.Extensions;

/// <summary>
///     Registers infrastructure implementations of application abstractions (repositories, hashing, object storage).
/// </summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    ///     Adds user and profile persistence and password hashing services.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration (reads the password pepper).</param>
    /// <param name="isProduction">Whether the application runs in production, where a real pepper is required.</param>
    /// <returns>The updated service collection.</returns>
    /// <exception cref="InvalidOperationException">In production, when no real password pepper is configured.</exception>
    public static IServiceCollection AddZagejmiUsers(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isProduction)
    {
        // Read eagerly so a missing pepper stops startup instead of the first sign-in.
        string pepper = PasswordPepper.Read(configuration, isProduction);

        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IAccountBanRepository, AccountBanRepository>();
        services.AddScoped<IProfileRepository, ProfileRepository>();
        services.AddScoped<IProfileEraser, ProfileEraser>();
        services.AddScoped<IPlayerReviewRepository, PlayerReviewRepository>();
        services.AddScoped<IServiceReviewRepository, ServiceReviewRepository>();
        services.AddScoped<IAccessTokenRevocations, AccessTokenRevocations>();
        services.AddSingleton<IPasswordHasher>(new Argon2PasswordHasher(pepper));
        services.AddSingleton<IEmailFingerprint>(new EmailFingerprint(pepper));

        return services;
    }

    /// <summary>
    ///     Adds the limits on sign-in, registration and verification emails (configuration section <c>RateLimiting</c>,
    ///     see <see cref="AuthRateLimitOptions" />), counted in memory. The caller registers an
    ///     <see cref="IClientAddressAccessor" />.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddZagejmiAuthRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AuthRateLimitOptions>(configuration.GetSection(AuthRateLimitOptions.SectionName));
        services.AddSingleton<IAttemptLimiter, InMemoryAttemptLimiter>();
        services.AddScoped<AuthRateLimiter>();

        return services;
    }

    /// <summary>
    ///     Adds image metadata persistence and MinIO-backed image storage. Reads the <c>Minio</c> configuration section
    ///     (<c>Endpoint</c>, <c>AccessKey</c>, <c>SecretKey</c>, <c>UseSsl</c>).
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddZagejmiImages(this IServiceCollection services, IConfiguration configuration)
    {
        IConfigurationSection minio = configuration.GetSection("Minio");
        string endpoint = minio["Endpoint"] ?? "localhost:9000";
        string accessKey = minio["AccessKey"] ?? throw new InvalidOperationException("Minio:AccessKey is not configured.");
        string secretKey = minio["SecretKey"] ?? throw new InvalidOperationException("Minio:SecretKey is not configured.");
        bool useSsl = minio.GetValue<bool>("UseSsl");

        services.AddSingleton<IMinioClient>(_ => new MinioClient()
            .WithEndpoint(endpoint)
            .WithCredentials(accessKey, secretKey)
            .WithSSL(useSsl)
            .Build());

        services.AddScoped<IImageStorage, MinioImageStorage>();
        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();
        services.AddScoped<ImageUploader>();
        services.AddScoped<IImageBlobRepository, ImageBlobRepository>();

        return services;
    }

    /// <summary>
    ///     Adds the Goin ledger, the wallet rules (configuration section <c>Wallets</c>), orders (<c>Orders</c>, admins in
    ///     <c>Admin</c>) and the background jobs that expire bonus Goins, time out orders, send order emails and
    ///     finish account deletions.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddZagejmiWallets(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<WalletOptions>(configuration.GetSection(WalletOptions.SectionName));
        services.AddScoped<IWalletRepository, WalletRepository>();
        services.AddHostedService<BonusExpiryService>();

        // Orders live next to the ledger (their money moves in the same database transaction).
        services.Configure<OrderOptions>(configuration.GetSection(OrderOptions.SectionName));
        services.Configure<AdminOptions>(configuration.GetSection(AdminOptions.SectionName));
        services.Configure<ReviewOptions>(configuration.GetSection(ReviewOptions.SectionName));
        services.AddScoped<IOrderRepository, OrderRepository>();
        services.AddHostedService<OrderTimeoutService>();
        services.AddScoped<IOrderNoticeRepository, OrderNoticeRepository>();
        services.AddScoped<IOrderMessageRepository, OrderMessageRepository>();
        services.AddHostedService<OrderNoticeService>();
        services.AddHostedService<AccountErasureService>();
        services.AddScoped<IPayoutRepository, PayoutRepository>();
        services.AddHostedService<PayoutNoticeService>();

        return services;
    }

    /// <summary>
    ///     Adds buying Goins through Stripe (configuration section <c>Stripe</c>). Without a key it stays turned off.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The application configuration.</param>
    /// <param name="isDevelopment">Whether the application runs on a developer's computer; nowhere else is it allowed yet.</param>
    /// <returns>The updated service collection.</returns>
    public static IServiceCollection AddZagejmiPayments(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isDevelopment)
    {
        IConfigurationSection section = configuration.GetSection(StripeOptions.SectionName);
        services.Configure<StripeOptions>(section);
        services.AddSingleton(StripeAccess.Check(section[nameof(StripeOptions.SecretKey)], isDevelopment));

        // One client for the whole application; it opens new connections now and then to notice DNS changes.
        services.AddSingleton<IPaymentGateway>(provider =>
        {
            IOptions<StripeOptions> options = provider.GetRequiredService<IOptions<StripeOptions>>();
            HttpClient client = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            {
                BaseAddress = options.Value.ApiBaseUrl,
                Timeout = TimeSpan.FromSeconds(20),
            };
            return new StripePaymentGateway(
                client,
                options,
                provider.GetRequiredService<StripeAccess>(),
                provider.GetRequiredService<TimeProvider>());
        });
        services.AddScoped<ITopUpRepository, TopUpRepository>();
        services.AddHostedService<TopUpService>();

        return services;
    }
}
