using System;

namespace Zagejmi.Application.Wallets.TopUps;

/// <summary>
///     The payment provider could not be reached or refused a request.
/// </summary>
public sealed class PaymentGatewayException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="PaymentGatewayException" /> class.
    /// </summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The cause, if any.</param>
    public PaymentGatewayException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
