using Microsoft.AspNetCore.Components.Server.Circuits;

namespace Zagejmi.Api.Services;

/// <summary>
///     Remembers the client IP address of a Blazor circuit. Circuit handlers are created together with the circuit, inside
///     the SignalR call that starts it, where the connection's HTTP context is still available.
/// </summary>
public sealed class ClientAddressCircuitHandler : CircuitHandler
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ClientAddressCircuitHandler" /> class.
    /// </summary>
    /// <param name="clientAddress">The circuit's address accessor.</param>
    public ClientAddressCircuitHandler(ClientAddressAccessor clientAddress)
    {
        clientAddress.Capture();
    }
}
