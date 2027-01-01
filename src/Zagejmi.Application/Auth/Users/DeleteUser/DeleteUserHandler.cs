using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Passwords;
using Zagejmi.Application.Auth.RateLimiting;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Application.Orders;
using Zagejmi.Application.Orders.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Orders;
using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.Users.DeleteUser;

/// <summary>
///     Deletes a user account after checking the password again. Orders whose service has not been provided yet are
///     cancelled and refunded first. Finished orders keep running without the account: the customer confirms or the
///     deadline passes, and an admin decides reported ones. An open payout blocks the deletion, and a user with bought
///     or earned Goins, or with Goins that may still arrive, has to confirm losing them.
///     Once the user is gone nothing can fail any more: the background job finishes what did not work.
/// </summary>
public sealed partial class DeleteUserHandler : IHandlerRequest<DeleteUserCommand, Result>
{
    private static readonly ErrorDetail InvalidPassword = ErrorDetail.Validation(
        "User.InvalidPassword",
        "Nesprávné heslo. Účet zůstal beze změny.");

    private static readonly ErrorDetail OrdersChanged = new(
        "User.OrdersChanged",
        "Některá z tvých objednávek se právě změnila. Zkus účet smazat znovu.",
        ErrorType.Conflict);

    private static readonly ErrorDetail OpenPayout = new(
        "User.OpenPayout",
        "Čeká ti výplata na účet. Zruš ji, nebo počkej, až bude vyřízená, a pak účet smaž.",
        ErrorType.Conflict);

    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly IOrderRepository orderRepository;
    private readonly OrderMoney orderMoney;
    private readonly AccountDeletionCheck deletionCheck;
    private readonly AccountEraser eraser;
    private readonly IEmailSender emailSender;
    private readonly IPasswordHasher passwordHasher;
    private readonly AuthRateLimiter rateLimiter;
    private readonly TimeProvider clock;
    private readonly ILogger<DeleteUserHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DeleteUserHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="orderRepository">The order repository.</param>
    /// <param name="orderMoney">Stores the cancellations with their refunds.</param>
    /// <param name="deletionCheck">Counts what the user loses.</param>
    /// <param name="eraser">Removes what the user leaves behind.</param>
    /// <param name="emailSender">Sends the confirmation.</param>
    /// <param name="passwordHasher">The password hasher.</param>
    /// <param name="rateLimiter">Limits password guesses, together with sign-in attempts.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="logger">The logger.</param>
    public DeleteUserHandler(
        IUserRepository userRepository,
        IProfileRepository profileRepository,
        IOrderRepository orderRepository,
        OrderMoney orderMoney,
        AccountDeletionCheck deletionCheck,
        AccountEraser eraser,
        IEmailSender emailSender,
        IPasswordHasher passwordHasher,
        AuthRateLimiter rateLimiter,
        TimeProvider clock,
        ILogger<DeleteUserHandler> logger)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.orderRepository = orderRepository;
        this.orderMoney = orderMoney;
        this.deletionCheck = deletionCheck;
        this.eraser = eraser;
        this.emailSender = emailSender;
        this.passwordHasher = passwordHasher;
        this.rateLimiter = rateLimiter;
        this.clock = clock;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result> Handle(DeleteUserCommand request, CancellationToken cancellationToken = default)
    {
        User? user = await this.userRepository.GetByIdAsync(request.Id, cancellationToken);
        if (user is null)
        {
            return Result.Failure(ErrorDetail.NotFound(nameof(User), request.Id));
        }

        if (this.rateLimiter.TryLogin(user.AuthCredentials.UserName) is { } tooMany)
        {
            return Result.Failure(tooMany);
        }

        if (string.IsNullOrEmpty(request.Password)
            || !this.passwordHasher.Verify(user.AuthCredentials.PasswordHash, request.Password))
        {
            return Result.Failure(InvalidPassword);
        }

        if (Check(await this.deletionCheck.GetAsync(user.Id, cancellationToken), request.ForfeitGoins) is { } refused)
        {
            return Result.Failure(refused);
        }

        Result refunded = await this.CancelOpenOrdersAsync(user.Id, cancellationToken);
        if (refunded.IsFailure)
        {
            return refunded;
        }

        await this.userRepository.RemoveAsync(user.Id, cancellationToken);
        try
        {
            // Not cancellable: the account is already gone, so the user cannot come back to finish this.
            await this.eraser.EraseAsync(user.Id, CancellationToken.None);
        }
        catch (Exception ex)
        {
            this.LogEraseFailed(ex, user.Id);
        }

        await this.SendConfirmationAsync(user);

        return Result.Success();
    }

    private static ErrorDetail? Check(AccountDeletionSummary summary, bool forfeit)
    {
        if (summary.HasOpenPayout)
        {
            return OpenPayout;
        }

        if (forfeit || !summary.LosesGoins)
        {
            return null;
        }

        List<string> lost = [];
        if (summary.PaidGoins > 0)
        {
            lost.Add($"Koupené Goiny: {CzechText.Goins(summary.PaidGoins)}.");
        }

        if (summary.Earnings > 0)
        {
            lost.Add($"Výdělek: {CzechText.Goins(summary.Earnings)}.");
        }

        if (summary.PendingGoins > 0)
        {
            lost.Add($"Ještě ti může přijít: {CzechText.Goins(summary.PendingGoins)}.");
        }

        return new ErrorDetail(
            "User.LosesGoins",
            $"{string.Join(' ', lost)} Smazáním účtu o to přijdeš, potvrď to prosím.",
            ErrorType.Conflict);
    }

    private async Task SendConfirmationAsync(User user)
    {
        const string html =
            """
            <p>Ahoj,</p>
            <p>tvůj účet na Zagejmi je smazaný i s profily, službami a fotkami. Přihlásit se k němu už nejde.</p>
            <p>Pokud jsi o smazání nežádal(a) ty, někdo jiný znal tvoje heslo. Změň si ho všude, kde používáš stejné.</p>
            <p style="color:#666666;font-size:13px">Tohle je poslední e-mail k tomuto účtu. Neodpovídej na něj.</p>
            """;
        try
        {
            await this.emailSender.SendEmailAsync(
                user.AuthCredentials.Email,
                "Účet je smazaný",
                html,
                CancellationToken.None);
        }
        catch (Exception ex)
        {
            this.LogEmailFailed(ex, user.Id);
        }
    }

    private async Task<Result> CancelOpenOrdersAsync(Guid userId, CancellationToken cancellationToken)
    {
        List<Guid> profileIds = [];
        if (await this.profileRepository.GetCustomerByUserIdAsync(userId, cancellationToken) is { } customer)
        {
            profileIds.Add(customer.Id);
        }

        if (await this.profileRepository.GetPlayerByUserIdAsync(userId, cancellationToken) is { } player)
        {
            profileIds.Add(player.Id);
        }

        foreach (Order order in await this.orderRepository.GetOpenAsync(profileIds, cancellationToken))
        {
            DateTimeOffset now = this.clock.GetUtcNow();
            OrderStatus previous = order.Status;
            Order.MoneyMove move = order.CancelForDeletedAccount(now);
            OrderWriteOutcome outcome = await this.orderMoney.SaveAsync(order, previous, move, now, cancellationToken);
            if (outcome != OrderWriteOutcome.Saved)
            {
                // The other side acted at the same moment. The account stays; trying again picks up where this ended.
                return Result.Failure(OrdersChanged);
            }
        }

        return Result.Success();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending the confirmation to deleted user {UserId} failed.")]
    private partial void LogEmailFailed(Exception exception, Guid userId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Erasing the data of deleted user {UserId} failed.")]
    private partial void LogEraseFailed(Exception exception, Guid userId);
}
