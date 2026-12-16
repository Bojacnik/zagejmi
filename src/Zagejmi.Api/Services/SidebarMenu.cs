using System.Collections.Generic;

using Microsoft.AspNetCore.Components.Routing;

namespace Zagejmi.Api.Services;

/// <summary>
///     One link in the sidebar.
/// </summary>
/// <param name="Href">The page address.</param>
/// <param name="Label">The visible text.</param>
/// <param name="Match">How the link decides it is the active page.</param>
public sealed record SidebarLink(string Href, string Label, NavLinkMatch Match = NavLinkMatch.All);

/// <summary>
///     The sidebar content of one section: a heading and its links.
/// </summary>
/// <param name="Title">The heading.</param>
/// <param name="Links">The links, in order.</param>
public sealed record SidebarGroup(string Title, IReadOnlyList<SidebarLink> Links);

/// <summary>
///     What the sidebar shows for each top-level section. Every link must lead to an existing page.
/// </summary>
public static class SidebarMenu
{
    /// <summary>
    ///     Gets the sidebar of a section for the given visitor.
    /// </summary>
    /// <param name="section">The section, as <see cref="SidebarStateService.SelectedPage" /> names it.</param>
    /// <param name="isAuthenticated">Whether the visitor is signed in.</param>
    /// <param name="isAdmin">Whether the visitor is an admin.</param>
    /// <returns>The sidebar content, or <see langword="null" /> when the section has no sidebar.</returns>
    public static SidebarGroup? For(string section, bool isAuthenticated, bool isAdmin)
    {
        return section switch
        {
            "Login" or "Register" => null,
            "People" => new SidebarGroup("Hráči", Links(
                new SidebarLink("/people", "Najít hráče"),
                isAuthenticated ? new SidebarLink("/profile", "Stát se hráčem") : null)),
            "Services" => new SidebarGroup("Služby", Links(
                new SidebarLink("/services", "Všechny služby"),
                isAuthenticated ? new SidebarLink("/profile", "Nabídnout službu") : null)),
            "Orders" when isAuthenticated => new SidebarGroup("Objednávky", Links(
                new SidebarLink("/orders", "Moje objednávky"),
                new SidebarLink("/orders/incoming", "Objednávky mých služeb"),
                isAdmin ? new SidebarLink("/admin/orders", "Nahlášené objednávky") : null)),
            "Wallets" when isAuthenticated => new SidebarGroup("Peněženka", Links(
                new SidebarLink("/wallet", "Zůstatek a historie"),
                new SidebarLink("/services", "Utratit Goiny"))),
            "Profile" when isAuthenticated => new SidebarGroup("Profil", Links(
                new SidebarLink("/profile", "Moje profily"),
                new SidebarLink("/orders", "Moje objednávky"),
                new SidebarLink("/wallet", "Peněženka"))),
            _ when isAuthenticated => new SidebarGroup("Rychlé odkazy", Links(
                new SidebarLink("/", "Přehled"),
                new SidebarLink("/services", "Najít službu"),
                new SidebarLink("/people", "Najít hráče"),
                new SidebarLink("/orders", "Moje objednávky"),
                new SidebarLink("/wallet", "Peněženka"))),
            _ => new SidebarGroup("Začínáme", Links(
                new SidebarLink("/", "Přehled"),
                new SidebarLink("/services", "Najít službu"),
                new SidebarLink("/people", "Najít hráče"),
                new SidebarLink("/register", "Vytvořit účet"),
                new SidebarLink("/login", "Přihlásit se"))),
        };
    }

    private static SidebarLink[] Links(params SidebarLink?[] links)
    {
        List<SidebarLink> result = [];
        foreach (SidebarLink? link in links)
        {
            if (link is not null)
            {
                result.Add(link);
            }
        }

        return [.. result];
    }
}
