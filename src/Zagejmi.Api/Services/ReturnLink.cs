using System;
using System.Linq;

namespace Zagejmi.Api.Services;

/// <summary>
///     Sign-in and registration links that lead back to where the visitor was (?ReturnUrl=).
/// </summary>
public static class ReturnLink
{
    private const string Home = "/";

    /// <summary>
    ///     Returns the address when it is a path on this site, otherwise the home page. Browsers read "//host" and
    ///     "/\host" as another site and skip tabs and new lines inside an address, so none of those pass.
    /// </summary>
    /// <param name="returnUrl">The address from the query.</param>
    /// <returns>A path that is safe to navigate to.</returns>
    public static string Safe(string? returnUrl)
    {
        bool isLocal = !string.IsNullOrEmpty(returnUrl)
                       && returnUrl[0] == '/'
                       && (returnUrl.Length == 1 || returnUrl[1] is not ('/' or '\\'))
                       && !returnUrl.Any(char.IsControl);
        return isLocal ? returnUrl! : Home;
    }

    /// <summary>
    ///     Adds the way back to a link to the sign-in or registration page.
    /// </summary>
    /// <param name="page">The page, possibly with a query.</param>
    /// <param name="returnUrl">Where to go afterwards; the home page and unsafe addresses are left out.</param>
    /// <returns>The link.</returns>
    public static string To(string page, string? returnUrl)
    {
        ArgumentNullException.ThrowIfNull(page);
        string target = Safe(returnUrl);
        return target == Home
            ? page
            : $"{page}{(page.Contains('?', StringComparison.Ordinal) ? '&' : '?')}ReturnUrl={Uri.EscapeDataString(target)}";
    }
}
