using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Components;

using Zagejmi.Api.Services;

namespace Zagejmi.Api.Tests;

/// <summary>
///     Checks a link against the app's <c>@page</c> routes.
/// </summary>
internal static class RouteCheck
{
    /// <summary>
    ///     Gets whether some page answers the link's path (query and fragment ignored).
    /// </summary>
    /// <param name="href">The link, e.g. <c>/people?gender=Men</c>.</param>
    /// <returns><see langword="true" /> when a page's route template matches.</returns>
    public static bool PageExists(string href)
    {
        string path = href.Split('?', '#')[0];
        return PageTemplates().Any(template => Regex.IsMatch(path, TemplateToRegex(template), RegexOptions.IgnoreCase));
    }

    private static IEnumerable<string> PageTemplates()
    {
        return typeof(SidebarMenu).Assembly.GetTypes()
            .Where(t => typeof(IComponent).IsAssignableFrom(t))
            .SelectMany(t => t.GetCustomAttributes<RouteAttribute>())
            .Select(r => r.Template);
    }

    private static string TemplateToRegex(string template)
    {
        string body = Regex.Replace(Regex.Escape(template.TrimEnd('/')), @"\\\{[^}]+}", "[^/]+");
        return "^" + (body.Length == 0 ? "/" : body) + "/?$";
    }
}
