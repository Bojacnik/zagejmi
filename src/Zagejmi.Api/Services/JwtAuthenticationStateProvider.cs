using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Components.Authorization;

using Zagejmi.Application.Auth.Users.LogoutUser;

namespace Zagejmi.Api.Services;

/// <summary>
///     Authentication state of one Blazor circuit, backed by the access token in protected browser storage. The token is
///     trusted only after the same checks the API does (signature, issuer, audience, lifetime, revocation), and an open
///     circuit re-checks it periodically, so signing out elsewhere or the token expiring ends the session here too.
/// </summary>
public sealed class JwtAuthenticationStateProvider : AuthenticationStateProvider, IDisposable
{
    /// <summary>
    ///     How often an open circuit re-checks its token.
    /// </summary>
    public static readonly TimeSpan RevalidationInterval = TimeSpan.FromMinutes(1);

    private readonly IAccessTokenStorage storage;
    private readonly AccessTokenValidator validator;
    private readonly LogoutUserHandler logoutHandler;
    private readonly CancellationTokenSource revalidationStop = new();

    private string? currentToken;
    private int revalidationStarted;

    /// <summary>
    ///     Initializes a new instance of the <see cref="JwtAuthenticationStateProvider" /> class.
    /// </summary>
    /// <param name="storage">Where the access token is kept in the browser.</param>
    /// <param name="validator">Checks the access token like the API does.</param>
    /// <param name="logoutHandler">Revokes the token on sign-out.</param>
    public JwtAuthenticationStateProvider(
        IAccessTokenStorage storage,
        AccessTokenValidator validator,
        LogoutUserHandler logoutHandler)
    {
        this.storage = storage;
        this.validator = validator;
        this.logoutHandler = logoutHandler;
    }

    /// <inheritdoc />
    public override async Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        string? token = await this.storage.GetAsync();
        if (string.IsNullOrWhiteSpace(token))
        {
            this.currentToken = null;
            return Anonymous();
        }

        ValidatedAccessToken? validated = await this.validator.ValidateAsync(token);
        if (validated is null)
        {
            // Forged, expired or revoked: never trust it again in this browser.
            this.currentToken = null;
            await this.storage.DeleteAsync();
            return Anonymous();
        }

        this.Track(token);
        return Authenticated(token, validated);
    }

    /// <summary>
    ///     Stores a freshly issued access token and publishes the signed-in state.
    /// </summary>
    /// <param name="accessToken">JWT access token.</param>
    /// <returns>A task that completes after the token is stored and the state is published.</returns>
    public async Task SetTokenAsync(string accessToken)
    {
        ValidatedAccessToken? validated = await this.validator.ValidateAsync(accessToken);
        if (validated is null)
        {
            await this.ClearTokensAsync();
            return;
        }

        await this.storage.SetAsync(accessToken);
        this.Track(accessToken);
        this.NotifyAuthenticationStateChanged(Task.FromResult(Authenticated(accessToken, validated)));
    }

    /// <summary>
    ///     Signs out: revokes the access token on the server (so copies of it stop working), then forgets it here.
    /// </summary>
    /// <returns>A task that completes after the token is revoked and removed.</returns>
    public async Task SignOutAsync()
    {
        try
        {
            string? token = await this.storage.GetAsync() ?? this.currentToken;
            ValidatedAccessToken? validated = token is null ? null : await this.validator.ValidateAsync(token);
            if (validated is not null)
            {
                await this.logoutHandler.Handle(
                    new LogoutUserCommand(validated.UserId, validated.JwtId, validated.ExpiresAt));
            }
        }
        finally
        {
            await this.ClearTokensAsync();
        }
    }

    /// <summary>
    ///     Forgets the stored token without revoking it and transitions to the anonymous state.
    /// </summary>
    /// <returns>A task that completes after the token is removed and the anonymous state is published.</returns>
    public async Task ClearTokensAsync()
    {
        this.currentToken = null;
        await this.storage.DeleteAsync();
        this.NotifyAuthenticationStateChanged(Task.FromResult(Anonymous()));
    }

    /// <summary>
    ///     Re-checks the token this circuit is signed in with and publishes the anonymous state when it is no longer
    ///     valid (revoked, expired). Runs periodically; public so it can be tested.
    /// </summary>
    /// <param name="cancellationToken">A token to cancel the check.</param>
    /// <returns><see langword="true" /> while the circuit stays signed in.</returns>
    public async Task<bool> RevalidateAsync(CancellationToken cancellationToken = default)
    {
        string? token = this.currentToken;
        if (token is null)
        {
            return false;
        }

        if (await this.validator.ValidateAsync(token, cancellationToken) is not null)
        {
            return true;
        }

        // Only sign out if no other token was stored in the meantime.
        if (Interlocked.CompareExchange(ref this.currentToken, null, token) == token)
        {
            this.NotifyAuthenticationStateChanged(Task.FromResult(Anonymous()));
        }

        return false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.revalidationStop.Cancel();
        this.revalidationStop.Dispose();
    }

    private static AuthenticationState Anonymous()
    {
        return new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity()));
    }

    private static AuthenticationState Authenticated(string token, ValidatedAccessToken validated)
    {
        List<Claim> claims = validated.Claims.ToList();
        claims.Add(new Claim("access_token", token));
        claims.Add(new Claim(ClaimTypes.NameIdentifier, validated.UserId.ToString()));

        string? email = claims.FirstOrDefault(c => c.Type == JwtRegisteredClaimNames.Email)?.Value;
        if (!string.IsNullOrWhiteSpace(email))
        {
            claims.Add(new Claim(ClaimTypes.Email, email));
        }

        string? username = claims.FirstOrDefault(c => c.Type == JwtRegisteredClaimNames.UniqueName)?.Value;
        if (!string.IsNullOrWhiteSpace(username))
        {
            claims.Add(new Claim(ClaimTypes.Name, username));
        }

        return new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(claims, "jwt")));
    }

    private void Track(string token)
    {
        this.currentToken = token;
        if (Interlocked.Exchange(ref this.revalidationStarted, 1) == 0)
        {
            _ = this.RevalidatePeriodicallyAsync(this.revalidationStop.Token);
        }
    }

    private async Task RevalidatePeriodicallyAsync(CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(RevalidationInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                try
                {
                    await this.RevalidateAsync(cancellationToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // A database hiccup must not sign the user out or crash the circuit; the next tick retries.
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The circuit ended.
        }
    }
}
