using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

using Zagejmi.Application.Wallets.TopUps;

namespace Zagejmi.Api.Controllers;

/// <summary>
///     Receives messages from the payment provider.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
public class PaymentsController : ControllerBase
{
    private const int MaxMessageBytes = 256 * 1024;

    private readonly IPaymentGateway gateway;
    private readonly SyncTopUpHandler sync;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PaymentsController" /> class.
    /// </summary>
    /// <param name="gateway">The payment provider.</param>
    /// <param name="sync">Looks payments up.</param>
    public PaymentsController(IPaymentGateway gateway, SyncTopUpHandler sync)
    {
        this.gateway = gateway;
        this.sync = sync;
    }

    /// <summary>
    ///     Takes a signed message from Stripe. It only says which payment to look up. An error makes Stripe send it again.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>200, or 400 for a message that is not signed by Stripe.</returns>
    [HttpPost("stripe")]
    [AllowAnonymous]
    [RequestSizeLimit(MaxMessageBytes)]
    public async Task<IActionResult> Stripe(CancellationToken cancellationToken)
    {
        using StreamReader reader = new(this.Request.Body);
        string body = await reader.ReadToEndAsync(cancellationToken);
        if (this.gateway.ReadNotice(body, this.Request.Headers["Stripe-Signature"]) is not { } notice)
        {
            return this.BadRequest();
        }

        await this.sync.HandleNoticeAsync(notice, cancellationToken);
        return this.Ok();
    }
}
