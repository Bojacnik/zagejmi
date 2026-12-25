using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles.Customers;
using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Wallets.TopUps;

/// <summary>
///     Starts a purchase of Goins.
/// </summary>
/// <param name="UserId">The signed-in user.</param>
/// <param name="Goins">One of <see cref="TopUp.Packages" />.</param>
/// <param name="ReturnUrl">A page of this site to offer after paying, or <see langword="null" />.</param>
public sealed record StartTopUpCommand(Guid UserId, long Goins, string? ReturnUrl = null);

/// <summary>
///     Stores a new top-up and opens the payment page for it. The price always comes from the package, never from the
///     browser.
/// </summary>
public sealed partial class StartTopUpHandler : IHandlerRequest<StartTopUpCommand, Result<Uri>>
{
    /// <summary>
    ///     The page the customer comes back to.
    /// </summary>
    public const string PagePath = "/wallet/top-up";

    private const int MaxStartedPerHour = 10;
    private const int MaxReturnUrlLength = 500;

    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly ITopUpRepository topUpRepository;
    private readonly IPaymentGateway gateway;
    private readonly ISiteLinks links;
    private readonly TimeProvider clock;
    private readonly ILogger<StartTopUpHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="StartTopUpHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="topUpRepository">The top-up repository.</param>
    /// <param name="gateway">The payment provider.</param>
    /// <param name="links">Builds links to the site.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="logger">The logger.</param>
    public StartTopUpHandler(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        ITopUpRepository topUpRepository,
        IPaymentGateway gateway,
        ISiteLinks links,
        TimeProvider clock,
        ILogger<StartTopUpHandler> logger)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.topUpRepository = topUpRepository;
        this.gateway = gateway;
        this.links = links;
        this.clock = clock;
        this.logger = logger;
    }

    /// <summary>
    ///     Starts the purchase.
    /// </summary>
    /// <param name="request">The command.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The payment page to send the customer to, or a failure.</returns>
    public async Task<Result<Uri>> Handle(StartTopUpCommand request, CancellationToken cancellationToken = default)
    {
        if (!this.gateway.IsAvailable)
        {
            return Result<Uri>.Failure(TopUpErrors.Unavailable);
        }

        if (!TopUp.Packages.Contains(request.Goins))
        {
            return Result<Uri>.Failure(TopUpErrors.UnknownPackage);
        }

        User? user = await this.userRepository.GetByIdAsync(request.UserId, cancellationToken);
        CustomerProfile? customer = user is null
            ? null
            : await this.profileRepository.GetCustomerByUserIdAsync(user.Id, cancellationToken);
        if (user is null || customer is null)
        {
            return Result<Uri>.Failure(ErrorDetail.NotFound(nameof(User), request.UserId));
        }

        if (user.IsGhostMode)
        {
            return Result<Uri>.Failure(TopUpErrors.GhostMode);
        }

        DateTimeOffset now = this.clock.GetUtcNow();
        if (await this.topUpRepository.CountStartedAsync(customer.Id, now.AddHours(-1), cancellationToken) >= MaxStartedPerHour)
        {
            return Result<Uri>.Failure(TopUpErrors.TooMany);
        }

        // Stored first, so there is never a payment page we know nothing about.
        TopUp topUp = new()
        {
            Id = Guid.CreateVersion7(),
            CustomerProfileId = customer.Id,
            Goins = request.Goins,
            CreatedAt = now,
        };
        await this.topUpRepository.AddAsync(topUp, cancellationToken);

        string back = request.ReturnUrl is { Length: > 0 and <= MaxReturnUrlLength } url
            ? $"&ReturnUrl={Uri.EscapeDataString(url)}"
            : string.Empty;
        try
        {
            PaymentPage page = await this.gateway.OpenAsync(
                topUp,
                this.links.To($"{PagePath}?paid={topUp.Id}{back}"),
                this.links.To($"{PagePath}?cancelled=true&package={topUp.Goins}{back}"),
                cancellationToken);
            TopUpWriteOutcome saved = await this.topUpRepository.SaveAsync(topUp with { SessionId = page.SessionId }, [], cancellationToken);
            return saved == TopUpWriteOutcome.Saved
                ? page.Url
                : throw new InvalidOperationException($"New top-up {topUp.Id} was changed by someone else.");
        }
        catch (PaymentGatewayException ex)
        {
            this.LogGatewayFailed(ex, topUp.Id);
            return Result<Uri>.Failure(TopUpErrors.GatewayDown);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The payment page of top-up {TopUpId} could not be opened.")]
    private partial void LogGatewayFailed(Exception exception, Guid topUpId);
}
