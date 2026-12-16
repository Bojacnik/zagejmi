using System;
using System.Collections.Generic;

using Microsoft.AspNetCore.WebUtilities;

using Zagejmi.Api.Localization;
using Zagejmi.Application.Profiles;
using Zagejmi.Application.Profiles.GetUserProfiles;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles;

namespace Zagejmi.Api.Services;

/// <summary>
///     One link in the sidebar.
/// </summary>
/// <param name="Href">The address, with query and fragment where the link switches a part of the page.</param>
/// <param name="Label">The visible text.</param>
/// <param name="IsActive">Whether the link is what the page shows now.</param>
public sealed record SidebarLink(string Href, string Label, bool IsActive = false);

/// <summary>
///     The profile shown above the sidebar links (name and a small avatar).
/// </summary>
/// <param name="DisplayName">The profile's public name.</param>
/// <param name="ImageUrl">The avatar, or <see langword="null" /> for a placeholder.</param>
public sealed record SidebarHeader(string DisplayName, string? ImageUrl);

/// <summary>
///     The sidebar of one page: a heading, an optional profile header and the links.
/// </summary>
/// <param name="Title">The heading (also the navigation's accessible name).</param>
/// <param name="Header">The profile header, on the profile pages only.</param>
/// <param name="Links">The links, in order.</param>
public sealed record SidebarGroup(string Title, SidebarHeader? Header, IReadOnlyList<SidebarLink> Links);

/// <summary>
///     Everything the sidebar is chosen from.
/// </summary>
/// <param name="Uri">The absolute address of the current page.</param>
/// <param name="IsAuthenticated">Whether the visitor is signed in.</param>
/// <param name="IsAdmin">Whether the visitor is an admin (only decides whether admin links show).</param>
/// <param name="Profiles">The signed-in user's profiles, once loaded.</param>
/// <param name="ActiveProfile">The profile the user acts as now (the nav bar switch).</param>
public sealed record SidebarContext(
    string Uri,
    bool IsAuthenticated,
    bool IsAdmin,
    UserProfilesView? Profiles,
    ProfileType ActiveProfile);

/// <summary>
///     What the sidebar shows on each page. The nav bar switches between the main pages; the sidebar only switches within
///     the current page's topic (its tabs, its parts, or sibling pages such as profile settings).
/// </summary>
public static class SidebarMenu
{
    /// <summary>
    ///     The query value of the Všichni tab of Hráči and Služby.
    /// </summary>
    public const string AllTab = "All";

    private static readonly GenderGroup[] Groups = [GenderGroup.Women, GenderGroup.Men, GenderGroup.Others];

    /// <summary>
    ///     Gets the sidebar of the current page.
    /// </summary>
    /// <param name="context">The page address, the visitor and their profiles.</param>
    /// <returns>The sidebar content, or <see langword="null" /> when the page has no sidebar.</returns>
    public static SidebarGroup? For(SidebarContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Uri uri = new(context.Uri);
        string path = uri.AbsolutePath.TrimEnd('/');
        Dictionary<string, Microsoft.Extensions.Primitives.StringValues> query = QueryHelpers.ParseQuery(uri.Query);
        string? Query(string name) => query.TryGetValue(name, out var value) ? value.ToString() : null;

        if (path.Equals("/profile/settings", StringComparison.OrdinalIgnoreCase))
        {
            return context.IsAuthenticated ? Settings(context) : null;
        }

        return SidebarStateService.SectionForPath(path) switch
        {
            "People" => Discovery("Hráči", "/people", Query("gender")),
            "Services" => Discovery("Služby", "/services", Query("gender")),
            "Orders" when context.IsAuthenticated => Orders(path, context.IsAdmin),
            "Wallets" when context.IsAuthenticated => new SidebarGroup("Peněženka", null, [
                new SidebarLink("/wallet#balance", "Zůstatek"),
                new SidebarLink("/wallet#history", "Historie"),
            ]),
            "Profile" when context.IsAuthenticated => Profile(context, Query("type")),
            _ => null,
        };
    }

    private static SidebarGroup Discovery(string title, string basePath, string? gender)
    {
        string? active = ActiveTab(gender);

        List<SidebarLink> links = [new SidebarLink(basePath, "Přehled", active is null)];
        foreach (GenderGroup group in Groups)
        {
            links.Add(new SidebarLink(
                $"{basePath}?gender={group}",
                CzechLabels.GenderGroupHeading(group),
                active == group.ToString()));
        }

        links.Add(new SidebarLink($"{basePath}?gender={AllTab}", "Všichni", active == AllTab));
        return new SidebarGroup(title, null, links);
    }

    /// <summary>
    ///     The tab the page shows: a group name, <see cref="AllTab" />, or <see langword="null" /> for Přehled (also for
    ///     unknown values, as the pages fall back to Přehled).
    /// </summary>
    private static string? ActiveTab(string? gender)
    {
        if (gender is null)
        {
            return null;
        }

        if (gender.Equals(AllTab, StringComparison.OrdinalIgnoreCase))
        {
            return AllTab;
        }

        return Enum.TryParse(gender, ignoreCase: true, out GenderGroup tab) && Array.IndexOf(Groups, tab) >= 0
            ? tab.ToString()
            : null;
    }

    private static SidebarGroup Orders(string path, bool isAdmin)
    {
        List<SidebarLink> links =
        [
            new SidebarLink("/orders", "Moje objednávky", Is(path, "/orders")),
            new SidebarLink("/orders/incoming", "Objednávky mých služeb", Is(path, "/orders/incoming")),
        ];
        if (isAdmin)
        {
            links.Add(new SidebarLink("/admin/orders", "Nahlášené objednávky", Is(path, "/admin/orders")));
        }

        return new SidebarGroup("Objednávky", null, links);
    }

    private static SidebarGroup Profile(SidebarContext context, string? type)
    {
        UserProfilesView? view = context.Profiles;
        GrammaticalGender gender = view?.GrammaticalGender ?? GrammaticalGender.Masculine;
        ProfileType? requested = Enum.TryParse(type, ignoreCase: true, out ProfileType parsed) ? parsed : null;
        ProfileType? shown = Shown(view, requested ?? context.ActiveProfile);

        List<SidebarLink> links = [];
        foreach (ProfileType existing in Existing(view))
        {
            links.Add(new SidebarLink($"/profile?type={existing}", CzechLabels.Role(existing, gender), existing == shown));
        }

        foreach (ProfileType missing in new[] { ProfileType.Customer, ProfileType.Player })
        {
            if (Summary(view, missing) is null)
            {
                links.Add(new SidebarLink(
                    $"/profile?create={missing}",
                    "Vytvořit profil " + Genitive(missing, gender)));
            }
        }

        if (shown == ProfileType.Player)
        {
            links.Add(new SidebarLink("/profile?type=Player#services", "Moje služby"));
        }
        else if (shown == ProfileType.Customer)
        {
            links.Add(new SidebarLink("/profile?type=Customer#stats", "Statistiky"));
        }

        return new SidebarGroup("Profil", Header(view, shown), links);
    }

    private static SidebarGroup Settings(SidebarContext context)
    {
        UserProfilesView? view = context.Profiles;
        List<SidebarLink> links = [new SidebarLink("/profile/settings#account", "Účet")];
        if (view is { Customer: not null, Player: not null })
        {
            links.Add(new SidebarLink("/profile/settings#default-profile", "Výchozí profil"));
        }

        links.Add(new SidebarLink("/profile/settings#ghost-mode", "Režim ducha"));
        return new SidebarGroup("Nastavení", Header(view, Shown(view, context.ActiveProfile)), links);
    }

    /// <summary>
    ///     The profile the page shows: the wanted one if the user has it, else whichever they have.
    /// </summary>
    private static ProfileType? Shown(UserProfilesView? view, ProfileType wanted)
    {
        if (Summary(view, wanted) is not null)
        {
            return wanted;
        }

        foreach (ProfileType existing in Existing(view))
        {
            return existing;
        }

        return null;
    }

    private static IEnumerable<ProfileType> Existing(UserProfilesView? view)
    {
        if (view?.Customer is not null)
        {
            yield return ProfileType.Customer;
        }

        if (view?.Player is not null)
        {
            yield return ProfileType.Player;
        }
    }

    private static ProfileSummary? Summary(UserProfilesView? view, ProfileType type)
    {
        return type == ProfileType.Player ? view?.Player : view?.Customer;
    }

    private static SidebarHeader? Header(UserProfilesView? view, ProfileType? shown)
    {
        return shown is { } type && Summary(view, type) is { } summary
            ? new SidebarHeader(summary.DisplayName, ImageUrls.For(summary.ImageId))
            : null;
    }

    private static string Genitive(ProfileType type, GrammaticalGender gender)
    {
        bool feminine = gender == GrammaticalGender.Feminine;
        return type == ProfileType.Player
            ? (feminine ? "hráčky" : "hráče")
            : (feminine ? "zákaznice" : "zákazníka");
    }

    private static bool Is(string path, string page)
    {
        return path.Equals(page, StringComparison.OrdinalIgnoreCase);
    }
}
