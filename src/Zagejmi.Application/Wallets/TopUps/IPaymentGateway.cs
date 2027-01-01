using System;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Domain.Wallets;

namespace Zagejmi.Application.Wallets.TopUps;

/// <summary>
///     The payment provider that takes real money for Goins.
/// </summary>
public interface IPaymentGateway
{
    /// <summary>
    ///     Gets a value indicating whether Goins can be bought here.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    ///     Opens a payment page for a top-up. Repeating it for the same top-up opens the same page.
    /// </summary>
    /// <param name="topUp">The top-up.</param>
    /// <param name="paidUrl">Where the customer goes after paying.</param>
    /// <param name="cancelledUrl">Where the customer goes to leave without paying.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The page.</returns>
    /// <exception cref="PaymentGatewayException">Thrown when the provider fails.</exception>
    Task<PaymentPage> OpenAsync(TopUp topUp, string paidUrl, string cancelledUrl, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Reads what happened with a payment.
    /// </summary>
    /// <param name="sessionId">The payment page.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state.</returns>
    /// <exception cref="PaymentGatewayException">Thrown when the provider fails.</exception>
    Task<PaymentState> GetAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Checks and reads a message the provider sent about a payment.
    /// </summary>
    /// <param name="body">The message exactly as received.</param>
    /// <param name="signature">Its signature.</param>
    /// <returns>What it is about, or <see langword="null" /> when it is not really from the provider.</returns>
    PaymentNotice? ReadNotice(string body, string? signature);
}

/// <summary>
///     An opened payment page.
/// </summary>
/// <param name="SessionId">The provider's identifier of the page.</param>
/// <param name="Url">The address to send the customer to.</param>
public sealed record PaymentPage(string SessionId, Uri Url);

/// <summary>
///     What the provider knows about a payment.
/// </summary>
/// <param name="Status">Whether it was paid.</param>
/// <param name="IsLive">Whether real money was used.</param>
/// <param name="Currency">The currency code in lower case.</param>
/// <param name="Amount">The amount in the smallest unit of the currency.</param>
/// <param name="PaymentId">The identifier of the payment, once paid.</param>
/// <param name="Returned">How much went back to the customer by refunds and disputes.</param>
public sealed record PaymentState(
    TopUpStatus Status,
    bool IsLive,
    string Currency,
    long Amount,
    string? PaymentId,
    long Returned);

/// <summary>
///     What a message from the provider is about. Both are empty for messages that do not concern top-ups.
/// </summary>
/// <param name="TopUpId">The top-up, when the message names it.</param>
/// <param name="PaymentId">The payment, when the message names it.</param>
public sealed record PaymentNotice(Guid? TopUpId, string? PaymentId);
