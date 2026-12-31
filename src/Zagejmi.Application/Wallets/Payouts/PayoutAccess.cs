namespace Zagejmi.Application.Wallets.Payouts;

/// <summary>
///     Whether players can ask for payouts. For now only on a developer's computer.
/// </summary>
/// <param name="IsAvailable">Whether new requests are accepted.</param>
public sealed record PayoutAccess(bool IsAvailable);
