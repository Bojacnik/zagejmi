using System;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;

namespace Zagejmi.Api.Services;

/// <summary>
///     Where the Blazor UI keeps the signed-in user's access token.
/// </summary>
public interface IAccessTokenStorage
{
    /// <summary>
    ///     Reads the stored access token.
    /// </summary>
    /// <returns>The token, or <see langword="null" /> when there is none or it cannot be read yet.</returns>
    Task<string?> GetAsync();

    /// <summary>
    ///     Stores the access token.
    /// </summary>
    /// <param name="accessToken">The JWT access token.</param>
    /// <returns>A task that completes once the token is stored.</returns>
    Task SetAsync(string accessToken);

    /// <summary>
    ///     Forgets the stored access token.
    /// </summary>
    /// <returns>A task that completes once the token is removed.</returns>
    Task DeleteAsync();
}

/// <summary>
///     Keeps the access token encrypted (Data Protection) in the browser's local storage.
/// </summary>
public sealed class ProtectedLocalAccessTokenStorage : IAccessTokenStorage
{
    private const string AccessTokenKey = "auth.access-token";

    // Written by earlier versions, which also issued refresh tokens; removed on sign-out.
    private const string LegacyRefreshTokenKey = "auth.refresh-token";

    private readonly ProtectedLocalStorage protectedLocalStorage;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProtectedLocalAccessTokenStorage" /> class.
    /// </summary>
    /// <param name="protectedLocalStorage">Protected local storage accessor.</param>
    public ProtectedLocalAccessTokenStorage(ProtectedLocalStorage protectedLocalStorage)
    {
        this.protectedLocalStorage = protectedLocalStorage;
    }

    /// <inheritdoc />
    public async Task<string?> GetAsync()
    {
        try
        {
            ProtectedBrowserStorageResult<string> stored =
                await this.protectedLocalStorage.GetAsync<string>(AccessTokenKey);

            return stored.Success ? stored.Value : null;
        }
        catch (InvalidOperationException)
        {
            // During static prerender, JS interop is unavailable.
            return null;
        }
    }

    /// <inheritdoc />
    public async Task SetAsync(string accessToken)
    {
        await this.protectedLocalStorage.SetAsync(AccessTokenKey, accessToken);
    }

    /// <inheritdoc />
    public async Task DeleteAsync()
    {
        await this.protectedLocalStorage.DeleteAsync(AccessTokenKey);
        await this.protectedLocalStorage.DeleteAsync(LegacyRefreshTokenKey);
    }
}
