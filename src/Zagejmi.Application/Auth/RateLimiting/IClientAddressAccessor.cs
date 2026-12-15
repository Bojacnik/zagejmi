namespace Zagejmi.Application.Auth.RateLimiting;

/// <summary>
///     The IP address of the client making the current request or owning the current Blazor circuit.
/// </summary>
public interface IClientAddressAccessor
{
    /// <summary>
    ///     Gets the client IP address, or <see langword="null" /> when it is not known.
    /// </summary>
    string? ClientAddress { get; }
}
