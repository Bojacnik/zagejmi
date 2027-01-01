using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Mail.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.Users.BanUser;

/// <summary>
///     Bans an account for good. Storing the ban signs the user out and blocks the mailbox at once; what follows cannot
///     undo it, and the background job finishes what did not work.
/// </summary>
public sealed partial class BanUserHandler : IHandlerRequest<BanUserCommand, Result<BanOutcome>>
{
    private readonly IUserRepository userRepository;
    private readonly IAccountBanRepository banRepository;
    private readonly BanRules rules;
    private readonly BanCompleter completer;
    private readonly IEmailSender emailSender;
    private readonly TimeProvider clock;
    private readonly ILogger<BanUserHandler> logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="BanUserHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="banRepository">The ban repository.</param>
    /// <param name="rules">Who may ban whom.</param>
    /// <param name="completer">Removes everything of the account.</param>
    /// <param name="emailSender">Sends the reason.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="logger">The logger.</param>
    public BanUserHandler(
        IUserRepository userRepository,
        IAccountBanRepository banRepository,
        BanRules rules,
        BanCompleter completer,
        IEmailSender emailSender,
        TimeProvider clock,
        ILogger<BanUserHandler> logger)
    {
        this.userRepository = userRepository;
        this.banRepository = banRepository;
        this.rules = rules;
        this.completer = completer;
        this.emailSender = emailSender;
        this.clock = clock;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<BanOutcome>> Handle(BanUserCommand request, CancellationToken cancellationToken = default)
    {
        if (!await this.rules.IsAdminAsync(request.AdminId, cancellationToken))
        {
            return Result<BanOutcome>.Failure(BanRules.AdminRequired);
        }

        string reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length == 0)
        {
            return Result<BanOutcome>.Failure(ErrorDetail.Validation("Ban.ReasonRequired", "Napiš důvod zákazu."));
        }

        if (reason.Length > AccountBan.ReasonMaxLength)
        {
            return Result<BanOutcome>.Failure(ErrorDetail.Validation(
                "Ban.ReasonTooLong",
                $"Důvod může mít nejvýše {AccountBan.ReasonMaxLength} znaků."));
        }

        User? user = await this.userRepository.GetByIdAsync(request.UserId, cancellationToken);
        if (await this.rules.RefusalAsync(request.AdminId, request.UserId, user, cancellationToken) is { } refusal)
        {
            return Result<BanOutcome>.Failure(refusal);
        }

        // Only a verified mailbox is blocked; anybody can register with a stranger's address.
        string? mailbox = user?.AuthCredentials.EmailVerifiedAt is null ? null : CanonicalEmail.For(user.AuthCredentials.Email);
        AccountBan ban = new(request.UserId, request.AdminId, reason, this.clock.GetUtcNow(), false);

        // Not cancellable from here on: a closed page must not leave a ban half done.
        if (await this.banRepository.TryBanAsync(ban, mailbox, CancellationToken.None) is null)
        {
            return Result<BanOutcome>.Failure(BanRules.AlreadyBanned);
        }

        bool completed = await this.CompleteAsync(request.UserId);
        return new BanOutcome(completed, user is null ? null : await this.SendReasonAsync(user, reason));
    }

    private async Task<bool> CompleteAsync(Guid userId)
    {
        try
        {
            return await this.completer.CompleteAsync(userId);
        }
        catch (Exception ex)
        {
            this.LogCompleteFailed(ex, userId);
            return false;
        }
    }

    private async Task<bool> SendReasonAsync(User user, string reason)
    {
        string html =
            $"""
             <p>Ahoj,</p>
             <p>tvůj účet na Zagejmi jsme natrvalo zablokovali. Profily, služby, fotky a recenze jsme smazali, rozběhnuté objednávky zrušili. Nový účet si založit nemůžeš.</p>
             <p>Důvod:<br>{WebUtility.HtmlEncode(reason).ReplaceLineEndings("<br>")}</p>
             <p style="color:#666666;font-size:13px">Tohle je poslední e-mail k tomuto účtu. Neodpovídej na něj.</p>
             """;
        try
        {
            await this.emailSender.SendEmailAsync(
                user.AuthCredentials.Email,
                "Účet na Zagejmi je zablokovaný",
                html,
                CancellationToken.None);
            return true;
        }
        catch (Exception ex)
        {
            // Only the kind of error: mail servers like to repeat the address in the message.
            this.LogEmailFailed(ex.GetType().Name, user.Id);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Removing the content of banned user {UserId} failed.")]
    private partial void LogCompleteFailed(Exception exception, Guid userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending the reason to banned user {UserId} failed: {Error}.")]
    private partial void LogEmailFailed(string error, Guid userId);
}
