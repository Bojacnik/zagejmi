using System.Collections.Generic;

using Zagejmi.Application.Profiles.GetUserProfiles;
using Zagejmi.Domain.Profiles;

namespace Zagejmi.Api.Services;

/// <summary>
///     One main page in the nav bar.
/// </summary>
/// <param name="Href">The page address.</param>
/// <param name="Label">The visible text.</param>
/// <param name="Section">The section that highlights it (see <see cref="SidebarStateService.SectionForPath" />).</param>
public sealed record NavbarItem(string Href, string Label, string Section);

/// <summary>
///     What the nav bar shows: the main pages, and the user menu behind the profile name.
/// </summary>
public static class NavbarMenu
{
    private static readonly NavbarItem About = new("/about", "O nás", "About");

    private static readonly NavbarItem[] PublicItems =
    [
        new("/", "Hráči", "People"),
        new("/services", "Služby", "Services"),
        About,
    ];

    private static readonly NavbarItem[] MemberItems =
    [
        .. PublicItems[..^1],
        new("/orders", "Objednávky", "Orders"),
        new("/wallet", "Peněženka", "Wallets"),
        About,
    ];

    /// <summary>
    ///     Gets the links of the user menu (Odhlásit is a separate button, as it is not a page).
    /// </summary>
    public static IReadOnlyList<SidebarLink> UserMenu { get; } =
    [
        new SidebarLink("/profile", "Profil"),
        new SidebarLink("/profile/settings", "Nastavení"),
    ];

    /// <summary>
    ///     Gets the main pages for the visitor. The profile is not one of them: it is in the user menu.
    /// </summary>
    /// <param name="isAuthenticated">Whether the visitor is signed in.</param>
    /// <returns>The nav bar links, in order.</returns>
    public static IReadOnlyList<NavbarItem> Items(bool isAuthenticated)
    {
        return isAuthenticated ? MemberItems : PublicItems;
    }

    /// <summary>
    ///     Gets the letter shown in place of a missing avatar.
    /// </summary>
    /// <param name="name">The profile or account name.</param>
    /// <returns>Its first letter in upper case, or "?" for a blank name.</returns>
    public static string Initial(string? name)
    {
        return string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();
    }

    /// <summary>
    ///     Gets the name and avatar on the user menu button: the active profile's, else the profile the user has, else
    ///     the account's name.
    /// </summary>
    /// <param name="profiles">The user's profiles, once loaded.</param>
    /// <param name="active">The profile the user acts as now.</param>
    /// <param name="username">The account's name from the sign-in.</param>
    /// <returns>The name and avatar (no avatar for the account).</returns>
    public static SidebarHeader Identity(UserProfilesView? profiles, ProfileType active, string? username)
    {
        ProfileSummary? summary = (active == ProfileType.Player ? profiles?.Player : profiles?.Customer)
                                  ?? profiles?.Customer
                                  ?? profiles?.Player;
        return summary is not null
            ? new SidebarHeader(summary.DisplayName, ImageUrls.For(summary.ImageId))
            : new SidebarHeader(string.IsNullOrWhiteSpace(username) ? "Účet" : username, null);
    }
}
