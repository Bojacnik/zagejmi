using Microsoft.AspNetCore.Http;

using Zagejmi.Application.Auth.RateLimiting;

namespace Zagejmi.Api.Services;

/// <summary>
///     The client IP address for the rate limits, after <c>UseForwardedHeaders</c> replaced the proxy's address with the
///     one from <c>X-Forwarded-For</c>. One instance per request, or per Blazor circuit: there the address is read when
///     the circuit opens (<see cref="ClientAddressCircuitHandler" />), because later UI events have no HTTP context.
/// </summary>
public sealed class ClientAddressAccessor : IClientAddressAccessor
{
    private readonly IHttpContextAccessor httpContextAccessor;
    private string? clientAddress;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ClientAddressAccessor" /> class.
    /// </summary>
    /// <param name="httpContextAccessor">The current HTTP context.</param>
    public ClientAddressAccessor(IHttpContextAccessor httpContextAccessor)
    {
        this.httpContextAccessor = httpContextAccessor;
    }

    /// <inheritdoc />
    public string? ClientAddress => this.clientAddress ??= this.Read();

    /// <summary>
    ///     Reads the address now, while the HTTP context (of the request or of the circuit's connection) is available.
    /// </summary>
    public void Capture()
    {
        this.clientAddress ??= this.Read();
    }

    private string? Read()
    {
        return this.httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    }
}
