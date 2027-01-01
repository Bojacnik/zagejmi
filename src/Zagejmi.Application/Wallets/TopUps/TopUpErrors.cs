using System;

using Zagejmi.Domain.Wallets;
using Zagejmi.Shared;

namespace Zagejmi.Application.Wallets.TopUps;

/// <summary>
///     Errors of buying Goins.
/// </summary>
internal static class TopUpErrors
{
    /// <summary>
    ///     Buying is turned off.
    /// </summary>
    public static readonly ErrorDetail Unavailable = new(
        "TopUp.Unavailable",
        "Dobíjení Goinů teprve připravujeme.",
        ErrorType.Conflict);

    /// <summary>
    ///     The amount is not one of the packages.
    /// </summary>
    public static readonly ErrorDetail UnknownPackage = ErrorDetail.Validation(
        "TopUp.Package",
        "Vyber jeden z nabízených balíčků.");

    /// <summary>
    ///     Ghosts can only browse.
    /// </summary>
    public static readonly ErrorDetail GhostMode = new(
        "User.GhostMode",
        "V režimu ducha si můžeš web jen prohlížet. Pro dobití režim ducha vypni.",
        ErrorType.Forbidden);

    /// <summary>
    ///     Too many payments were started.
    /// </summary>
    public static readonly ErrorDetail TooMany = new(
        "TopUp.TooMany",
        "Za poslední hodinu máš hodně zahájených plateb. Zkus to prosím později.",
        ErrorType.Conflict);

    /// <summary>
    ///     The payment provider does not answer.
    /// </summary>
    public static readonly ErrorDetail GatewayDown = new(
        "TopUp.GatewayDown",
        "Platební bránu se teď nepodařilo otevřít. Nic jsme ti neúčtovali, zkus to za chvíli znovu.",
        ErrorType.Conflict);

    /// <summary>
    ///     The top-up does not exist (or belongs to someone else).
    /// </summary>
    /// <param name="id">The top-up.</param>
    /// <returns>The error.</returns>
    public static ErrorDetail NotFound(Guid id) => ErrorDetail.NotFound(nameof(TopUp), id);
}
