using System;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Zagejmi.Api.Components;
using Zagejmi.Api.Extensions;
using Zagejmi.Api.Filters;
using Zagejmi.Api.Services;
using Zagejmi.Application.Auth.Tokens;
using Zagejmi.Application.Auth.Users.BanUser;
using Zagejmi.Application.Auth.Users.CreateUser;
using Zagejmi.Application.Auth.Users.DeleteUser;
using Zagejmi.Application.Auth.Users.EmailVerification;
using Zagejmi.Application.Auth.Users.LoginUser;
using Zagejmi.Application.Auth.Users.LogoutUser;
using Zagejmi.Application.Auth.Users.ResendVerificationEmail;
using Zagejmi.Application.Auth.Users.SetDefaultProfile;
using Zagejmi.Application.Auth.Users.SetGhostMode;
using Zagejmi.Application.Auth.Users.VerifyEmail;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.ChangeOrder;
using Zagejmi.Application.Orders.GetDisputedOrders;
using Zagejmi.Application.Orders.GetOrders;
using Zagejmi.Application.Orders.Messages;
using Zagejmi.Application.Orders.Notices;
using Zagejmi.Application.Orders.PlaceOrder;
using Zagejmi.Application.Orders.ProcessOrderTimeouts;
using Zagejmi.Application.Orders.ResolveDispute;
using Zagejmi.Application.Profiles.AddPlayerService;
using Zagejmi.Application.Profiles.CreatePlayerProfile;
using Zagejmi.Application.Profiles.DeletePlayerService;
using Zagejmi.Application.Profiles.GetPlayerDetail;
using Zagejmi.Application.Profiles.GetUserProfiles;
using Zagejmi.Application.Profiles.Reviews.DeletePlayerReview;
using Zagejmi.Application.Profiles.Reviews.DeleteServiceReview;
using Zagejmi.Application.Profiles.Reviews.GetPlayerReviews;
using Zagejmi.Application.Profiles.Reviews.GetServiceReviews;
using Zagejmi.Application.Profiles.Reviews.WritePlayerReview;
using Zagejmi.Application.Profiles.Reviews.WriteServiceReview;
using Zagejmi.Application.Profiles.SearchPlayers;
using Zagejmi.Application.Profiles.SearchServices;
using Zagejmi.Application.Profiles.SetPlayerBanner;
using Zagejmi.Application.Profiles.SetProfileImage;
using Zagejmi.Application.Profiles.UpdatePlayerService;
using Zagejmi.Application.Wallets.ExpireBonuses;
using Zagejmi.Application.Wallets.GetWallet;
using Zagejmi.Application.Wallets.GetWalletHistory;
using Zagejmi.Application.Wallets.GrantReward;
using Zagejmi.Application.Wallets.Payouts;
using Zagejmi.Application.Wallets.TopUps;
using Zagejmi.Infrastructure.Extensions;

namespace Zagejmi.Api;

/// <summary>
///     The main entry point for the Zagejmi.Api application.
///     This class is responsible for configuring and running the web application, including setting up services,
///     middleware, and the HTTP request pipeline.
/// </summary>
public static class Program
{
    /// <summary>
    ///     The main method that configures and runs the web application.
    /// </summary>
    /// <param name="args">The command-line arguments passed to the application.</param>
    /// <returns>A task that completes when the application shuts down.</returns>
    public static async Task Main(string[] args)
    {
        const string myAllowSpecificOrigins = "_myAllowSpecificOrigins";
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

        // The app is Czech-native: dates, numbers and currency use cs-CZ everywhere (incl. Blazor circuits).
        CultureInfo czech = CultureInfo.GetCultureInfo("cs-CZ");
        CultureInfo.DefaultThreadCurrentCulture = czech;
        CultureInfo.DefaultThreadCurrentUICulture = czech;

        // Configure routing to use lowercase URLs for consistency
        builder.Services.AddRouting(options => options.LowercaseUrls = true);

        // 1. Add services to the container.
        // Ghost mode is enforced for every controller action; enums are exchanged as strings ("Female", "Feminine").
        builder.Services
            .AddControllers(options => options.Filters.Add<GhostModeFilter>())
            .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

        string[] allowedOrigins = builder.Configuration
            .GetSection("Cors:AllowedOrigins")
            .Get<string[]>() ?? [];

        builder.Services.AddCors(options =>
        {
            options.AddPolicy(
                myAllowSpecificOrigins,
                policy =>
                {
                    policy.WithOrigins(allowedOrigins)
                        .AllowAnyHeader()
                        .AllowAnyMethod()
                        .AllowCredentials();
                });
        });

        builder.Services.AddHttpContextAccessor();

        // The real client IP behind the host Caddy, and the limits on sign-in, registration and verification emails.
        builder.Services.AddZagejmiForwardedHeaders(builder.Configuration);
        builder.Services.AddZagejmiRateLimiting(builder.Configuration);

        // Add Swagger
        builder.Services.AddZagejmiSwagger();

        // Add db contexts
        builder.Services.AddZagejmiDbContext(builder.Configuration);

        // Configure data protection to persist keys. "DataProtection:KeysPath" overrides the default location
        // (used by the Docker image, where the app user can only write to its home/volumes).
        string keyStorePath = builder.Configuration["DataProtection:KeysPath"]
                              ?? Path.Combine(
                                  Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                  "Zagejmi",
                                  "DataProtection");

        builder.Services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(keyStorePath))
            .SetApplicationName("Zagejmi");

        // This is a custom extension method that configures authentication services for the application.
        JwtSigningKey.EnsureSafe(builder.Configuration, builder.Environment.IsProduction());
        builder.Services.AddZagejmiAuthentication(builder.Configuration);
        builder.Services.AddAuthorization();

        // This is a service that provides functionality for generating and validating tokens used for authentication and authorization.
        builder.Services.AddScoped<ITokenService, TokenService>();

        // This is a custom extension method that configures email services for the application.
        builder.Services.AddZagejmiEmail(builder.Configuration);

        // Infrastructure implementations of application abstractions
        builder.Services.AddZagejmiUsers(builder.Configuration, builder.Environment.IsProduction());
        builder.Services.AddZagejmiImages(builder.Configuration);
        builder.Services.AddZagejmiWallets(builder.Configuration);
        builder.Services.AddZagejmiPayments(builder.Configuration, builder.Environment.IsDevelopment());
        builder.Services.AddSingleton(TimeProvider.System);

        // Application use-case handlers
        builder.Services.AddScoped<CreateUserHandler>();
        builder.Services.AddScoped<AccountDeletionCheck>();
        builder.Services.AddScoped<AccountEraser>();
        builder.Services.AddScoped<EraseAbandonedAccountsHandler>();
        builder.Services.AddScoped<GetAccountDeletionHandler>();
        builder.Services.AddScoped<DeleteUserHandler>();
        builder.Services.AddScoped<BanRules>();
        builder.Services.AddScoped<BanCompleter>();
        builder.Services.AddScoped<BanUserHandler>();
        builder.Services.AddScoped<FinishBansHandler>();
        builder.Services.AddScoped<FindAccountsHandler>();
        builder.Services.AddScoped<GetBanPreviewHandler>();
        builder.Services.AddScoped<LoginUserHandler>();
        builder.Services.AddScoped<LogoutUserHandler>();
        builder.Services.AddScoped<SetDefaultProfileHandler>();
        builder.Services.AddScoped<SetGhostModeHandler>();
        builder.Services.AddScoped<CreatePlayerProfileHandler>();
        builder.Services.AddScoped<GetUserProfilesHandler>();
        builder.Services.AddScoped<SearchPlayersHandler>();
        builder.Services.AddScoped<SearchServicesHandler>();
        builder.Services.AddScoped<GetPlayerDetailHandler>();
        builder.Services.AddScoped<SetProfileImageHandler>();
        builder.Services.AddScoped<SetPlayerBannerHandler>();
        builder.Services.AddScoped<AddPlayerServiceHandler>();
        builder.Services.AddScoped<UpdatePlayerServiceHandler>();
        builder.Services.AddScoped<DeletePlayerServiceHandler>();
        builder.Services.AddScoped<WritePlayerReviewHandler>();
        builder.Services.AddScoped<DeletePlayerReviewHandler>();
        builder.Services.AddScoped<GetPlayerReviewsHandler>();
        builder.Services.AddScoped<WriteServiceReviewHandler>();
        builder.Services.AddScoped<DeleteServiceReviewHandler>();
        builder.Services.AddScoped<GetServiceReviewsHandler>();
        builder.Services.AddScoped<GetOrderReviewHandler>();
        builder.Services.AddScoped<EmailVerificationMailer>();
        builder.Services.AddScoped<VerifyEmailHandler>();
        builder.Services.AddScoped<ResendVerificationEmailHandler>();
        builder.Services.AddScoped<GrantRewardHandler>();
        builder.Services.AddScoped<ExpireBonusesHandler>();
        builder.Services.AddScoped<GetWalletHandler>();
        builder.Services.AddScoped<GetWalletHistoryHandler>();
        builder.Services.AddScoped<StartTopUpHandler>();
        builder.Services.AddScoped<SyncTopUpHandler>();
        builder.Services.AddScoped<ProcessTopUpsHandler>();
        builder.Services.AddScoped<GetTopUpOffersHandler>();
        builder.Services.AddSingleton(new PayoutAccess(builder.Environment.IsDevelopment()));
        builder.Services.AddSingleton<IPayoutAccountProtector, PayoutAccountProtector>();
        builder.Services.AddScoped<RequestPayoutHandler>();
        builder.Services.AddScoped<CancelPayoutHandler>();
        builder.Services.AddScoped<GetPayoutsHandler>();
        builder.Services.AddScoped<GetOpenPayoutsHandler>();
        builder.Services.AddScoped<DecidePayoutHandler>();
        builder.Services.AddScoped<NotifyPayoutsHandler>();
        builder.Services.AddScoped<OrderMoney>();
        builder.Services.AddScoped<OpenOrderCanceller>();
        builder.Services.AddScoped<PlaceOrderHandler>();
        builder.Services.AddScoped<ChangeOrderHandler>();
        builder.Services.AddScoped<ResolveDisputeHandler>();
        builder.Services.AddScoped<ProcessOrderTimeoutsHandler>();
        builder.Services.AddScoped<DeliverOrderNoticesHandler>();
        builder.Services.AddScoped<GetOrdersHandler>();
        builder.Services.AddScoped<SendOrderMessageHandler>();
        builder.Services.AddScoped<ReadOrderMessagesHandler>();
        builder.Services.AddScoped<GetDisputedOrdersHandler>();

        // Blazor (interactive server) UI
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddCascadingAuthenticationState();
        builder.Services.AddScoped<IAccessTokenStorage, ProtectedLocalAccessTokenStorage>();
        builder.Services.AddScoped<AuthenticationStateProvider, JwtAuthenticationStateProvider>();

        // HTTP clients used by the Blazor pages. "WriteAPI" is a leftover name from the read/write split and now
        // points back at this same application.
        builder.Services.AddHttpClient();
        builder.Services.AddHttpClient(
            "WriteAPI",
            client => client.BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5178/"));

        // This is a service that manages the state of the sidebar in the application, allowing for dynamic updates and interactions.
        builder.Services.AddScoped<SidebarStateService>();

        // Signed-in user's profiles and the currently active one (Zákazník/Hráč), one instance per circuit.
        builder.Services.AddScoped<ActiveProfileService>();
        builder.Services.AddScoped<VisitorMemory>();

        // Balance of the active profile's wallet, shown in the top bar and refreshed on profile switches.
        builder.Services.AddScoped<WalletStateService>();

        // Liveness probe at /healthz; the deploy workflow waits for it before reporting success.
        builder.Services.AddHealthChecks();

        // Builds the WebApplication instance, which represents the configured web application and its services.
        WebApplication app = builder.Build();

        // First, so everything after it (rate limits, HTTPS detection, logs) sees the client's IP and scheme.
        app.UseForwardedHeaders();

        // Apply pending migrations on startup in Development, and in production when Database:MigrateOnStartup is set
        // (the Hetzner deployment does, see deploy/compose.yaml), so a deploy brings the schema up to date by itself.
        if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            await app.Services.MigrateZagejmiDatabasesAsync();
        }

        // Swagger only in development
        if (app.Environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint("v1/swagger.json", "Zagejmi.Api v1");
                options.RoutePrefix = "swagger";
            });
        }

        app.UseZagejmiExceptionHandling();

        // Enable HSTS (HTTP Strict Transport Security) in non-development environments to enforce secure connections
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        // Redirect HTTP requests to HTTPS, in development only and only when the app has an HTTPS address (the "https"
        // launch profile). In production the app speaks plain HTTP behind the host Caddy, which already redirects
        // http:// to https:// and forwards X-Forwarded-Proto: https; the only plain-HTTP requests that reach the app are
        // local ones like the deploy health check on 127.0.0.1:3000, which must not be redirected. Without an HTTPS
        // address (e.g. the "http" profile) there is nowhere to redirect to, and the middleware would only log
        // "Failed to determine the https port for redirect".
        bool hasHttpsAddress =
            (app.Configuration["urls"] ?? string.Empty).Contains("https://", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(app.Configuration["https_port"]);
        if (app.Environment.IsDevelopment() && hasHttpsAddress)
        {
            app.UseHttpsRedirection();
        }

        // An address with no page renders the Blazor "not found" page (still 404) instead of an empty body. The API
        // and health check keep their plain status codes.
        app.UseWhen(
            context => !context.Request.Path.StartsWithSegments("/api") && !context.Request.Path.StartsWithSegments("/healthz"),
            branch => branch.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true));

        // Add routing middleware to the pipeline to enable endpoint routing
        app.UseRouting();

        // Add CORS middleware BEFORE authentication
        app.UseCors(myAllowSpecificOrigins);

        // Per-IP limits of the [EnableRateLimiting] endpoints (sign-in, registration); needs the endpoint from routing.
        app.UseRateLimiter();

        // Add authentication and authorization to the pipeline
        app.UseAuthentication();
        app.UseAuthorization();

        app.UseAntiforgery();

        // Map controller routes to handle incoming HTTP requests
        app.MapControllers();

        app.MapHealthChecks("/healthz").AllowAnonymous();

        // Hráči moved to the home page; old links and bookmarks keep their gender group.
        app.MapGet("/people", (string? gender) => Results.Redirect(PlayersLink.For(PlayersLink.Parse(null, gender: gender)), permanent: true))
            .AllowAnonymous();

        // Služby were merged into the same catalog.
        app.MapGet(
                "/services",
                (string? game, string? gender, string? q) =>
                    Results.Redirect(PlayersLink.For(PlayersLink.Parse(game, gender: gender), search: q), permanent: true))
            .AllowAnonymous();
        app.MapGet(
                "/services/players/{id:guid}",
                (Guid id, string? gender) =>
                    Results.Redirect(PlayersLink.For(PlayersLink.Parse(null, gender: gender), id), permanent: true))
            .AllowAnonymous();

        // Map static assets and the Blazor UI
        app.MapStaticAssets();

        // The JWT lives in browser storage, so the server cannot see it on a full page load. [Authorize] on a page
        // would otherwise turn every reload/forceLoad of e.g. /profile into an empty 401. Pages are protected by
        // AuthorizeRouteView + RedirectToLogin once the interactive circuit can read the token; API controllers keep
        // their own [Authorize].
        app.MapRazorComponents<App>().AddInteractiveServerRenderMode().AllowAnonymous();

        // Start the application and listen for incoming requests
        await app.RunAsync();
    }
}
