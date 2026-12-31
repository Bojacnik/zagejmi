using System;

using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     Errors of player payouts.
/// </summary>
internal static class PayoutErrors
{
    /// <summary>
    ///     Payouts are turned off.
    /// </summary>
    public static readonly ErrorDetail Unavailable = new(
        "Payout.Unavailable",
        "Výplaty na účet teprve připravujeme.",
        ErrorType.Conflict);

    /// <summary>
    ///     The player did not confirm their age.
    /// </summary>
    public static readonly ErrorDetail NotAdult = ErrorDetail.Validation(
        "Payout.Adult",
        "Pro výplatu potvrď, že je ti aspoň 18 let.");

    /// <summary>
    ///     The amount is below the minimum.
    /// </summary>
    public static readonly ErrorDetail TooSmall = ErrorDetail.Validation(
        "Payout.TooSmall",
        $"Nejmenší výplata je {CzechText.Goins(Payout.MinGoins)}.");

    /// <summary>
    ///     The name of the account holder is missing or too long.
    /// </summary>
    public static readonly ErrorDetail Holder = ErrorDetail.Validation(
        "Payout.Holder",
        "Napiš jméno majitele účtu, nejvýš 100 znaků.");

    /// <summary>
    ///     The account number is not valid.
    /// </summary>
    public static readonly ErrorDetail Account = ErrorDetail.Validation(
        "Payout.Account",
        "Číslo účtu nesedí. Napiš české číslo účtu i s kódem banky, třeba 19-2000145399/0800.");

    /// <summary>
    ///     The password is wrong.
    /// </summary>
    public static readonly ErrorDetail Password = ErrorDetail.Validation(
        "Payout.Password",
        "Nesprávné heslo. O výplatu jsme nepožádali.");

    /// <summary>
    ///     The player already has an open payout.
    /// </summary>
    public static readonly ErrorDetail AlreadyOpen = new(
        "Payout.AlreadyOpen",
        "Jedna tvoje výplata už čeká na vyřízení. O další si řekni, až bude hotová.",
        ErrorType.Conflict);

    /// <summary>
    ///     The payout is not in the state the action needs.
    /// </summary>
    public static readonly ErrorDetail Changed = new(
        "Payout.Changed",
        "Výplata se mezitím změnila. Podívej se na její aktuální stav.",
        ErrorType.Conflict);

    /// <summary>
    ///     A refusal needs a reason.
    /// </summary>
    public static readonly ErrorDetail Reason = ErrorDetail.Validation(
        "Payout.Reason",
        $"Napiš důvod zamítnutí, nejvýš {Payout.RejectReasonMaxLength} znaků. Hráč ho uvidí.");

    /// <summary>
    ///     Admins do not decide their own payouts.
    /// </summary>
    public static readonly ErrorDetail Own = new(
        "Payout.Own",
        "Vlastní výplatu musí vyřídit jiný administrátor.",
        ErrorType.Forbidden);

    /// <summary>
    ///     Another admin is sending the money.
    /// </summary>
    public static readonly ErrorDetail OtherAdmin = new(
        "Payout.OtherAdmin",
        "Tuhle výplatu posílá jiný administrátor. Domluv se s ním, a pokud ji máš dokončit ty, nejdřív ji převezmi.",
        ErrorType.Conflict);

    /// <summary>
    ///     The user is not an admin.
    /// </summary>
    public static readonly ErrorDetail AdminRequired = new(
        "Admin.Required",
        "Tohle může jen administrátor.",
        ErrorType.Forbidden);

    /// <summary>
    ///     The player does not have enough Goins that can be paid out.
    /// </summary>
    /// <param name="available">What can be paid out.</param>
    /// <returns>The error.</returns>
    public static ErrorDetail NotEnough(long available) => ErrorDetail.Validation(
        "Payout.NotEnough",
        $"K výplatě teď máš {CzechText.Goins(available)}.");

    /// <summary>
    ///     The payout does not exist (or belongs to someone else).
    /// </summary>
    /// <param name="id">The payout.</param>
    /// <returns>The error.</returns>
    public static ErrorDetail NotFound(Guid id) => ErrorDetail.NotFound(nameof(Payout), id);
}
