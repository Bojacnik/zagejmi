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
using Zagejmi.Domain.Auth;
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
    private readonly OpenOrderCanceller orderCanceller;
    private readonly AccountDeletionCheck deletionCheck;
    private readonly AccountEraser eraser;
    private readonly IEmailSender emailSender;
    private readonly IPasswordHasher passwordHasher;
    private readonly AuthRateLimiter rateLimiter;
    private readonly ILogger<DeleteUserHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DeleteUserHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="orderCanceller">Cancels and refunds the open orders.</param>
    /// <param name="deletionCheck">Counts what the user loses.</param>
    /// <param name="eraser">Removes what the user leaves behind.</param>
    /// <param name="emailSender">Sends the confirmation.</param>
    /// <param name="passwordHasher">The password hasher.</param>
    /// <param name="rateLimiter">Limits password guesses, together with sign-in attempts.</param>
    /// <param name="logger">The logger.</param>
    public DeleteUserHandler(
        IUserRepository userRepository,
        OpenOrderCanceller orderCanceller,
        AccountDeletionCheck deletionCheck,
        AccountEraser eraser,
        IEmailSender emailSender,
        IPasswordHasher passwordHasher,
        AuthRateLimiter rateLimiter,
        ILogger<DeleteUserHandler> logger)
    {
        this.userRepository = userRepository;
        this.orderCanceller = orderCanceller;
        this.deletionCheck = deletionCheck;
        this.eraser = eraser;
        this.emailSender = emailSender;
        this.passwordHasher = passwordHasher;
        this.rateLimiter = rateLimiter;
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

        // Not cancellable from here on: a closed page must not leave cancelled orders with a living account.
        if (!await this.orderCanceller.CancelAsync(user.Id))
        {
            // The other side acted at the same moment. The account stays; trying again picks up where this ended.
            return Result.Failure(OrdersChanged);
        }

        await this.userRepository.RemoveAsync(user.Id, CancellationToken.None);
        try
        {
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending the confirmation to deleted user {UserId} failed.")]
    private partial void LogEmailFailed(Exception exception, Guid userId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Erasing the data of deleted user {UserId} failed.")]
    private partial void LogEraseFailed(Exception exception, Guid userId);
}
