using System;
using System.Linq;

using Xunit;

using Zagejmi.Api.Services;
using Zagejmi.Application.Profiles.GetUserProfiles;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The sidebar switches only within the page's topic, is chosen from the URL, and every link opens a real page.
/// </summary>
public sealed class SidebarMenuTests
{
    private const string PlayerPage = "/players/0195c3a4-0000-7000-8000-000000000000";
    private static readonly Guid CustomerImage = Guid.Parse("0195c3a4-0000-7000-8000-0000000000aa");

    private static readonly string[] TopicUris =
    [
        "/people", "/people?gender=Women", PlayerPage + "?gender=Men", "/services", "/services?gender=All",
        "/services/players/0195c3a4-0000-7000-8000-000000000000", "/orders", "/orders/incoming", "/admin/orders",
        "/wallet", "/profile", "/profile?type=Player", "/profile/settings",
    ];

    public static TheoryData<string, bool, bool, int> AllAudiences()
    {
        TheoryData<string, bool, bool, int> data = new();
        foreach (string uri in TopicUris)
        {
            data.Add(uri, false, false, 0);
            for (int profiles = 0; profiles < 3; profiles++)
            {
                data.Add(uri, true, false, profiles);
                data.Add(uri, true, true, profiles);
            }
        }

        return data;
    }

    [Fact]
    public void Settings_has_its_own_page()
    {
        Assert.True(RouteCheck.PageExists("/profile/settings"));
    }

    [Fact]
    public void Discovery_tabs_are_gone_from_the_pages()
    {
        Assert.DoesNotContain(typeof(SidebarMenu).Assembly.GetTypes(), t => t.Name == "DiscoveryTabs");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/login")]
    [InlineData("/register")]
    [InlineData("/not-found")]
    [InlineData("/verify-email")]
    [InlineData("/dashboard")]
    public void No_sidebar_outside_the_topics(string path)
    {
        Assert.Null(SidebarMenu.For(Ctx(path)));
        Assert.Null(SidebarMenu.For(Ctx(path, auth: false)));
    }

    [Theory]
    [MemberData(nameof(AllAudiences))]
    public void Every_link_opens_an_existing_page(string uri, bool auth, bool admin, int profiles)
    {
        SidebarGroup? group = SidebarMenu.For(Ctx(uri, auth, admin, Profiles(profiles)));
        if (group is null)
        {
            return;
        }

        Assert.NotEmpty(group.Links);
        foreach (SidebarLink link in group.Links)
        {
            Assert.True(RouteCheck.PageExists(link.Href), $"Sidebar link '{link.Label}' ({link.Href}) on {uri} has no page.");
        }
    }

    [Theory]
    [MemberData(nameof(AllAudiences))]
    public void No_link_leaves_the_topic(string uri, bool auth, bool admin, int profiles)
    {
        SidebarGroup? group = SidebarMenu.For(Ctx(uri, auth, admin, Profiles(profiles)));
        if (group is null)
        {
            return;
        }

        string[] roots = uri switch
        {
            _ when uri.StartsWith("/people", StringComparison.Ordinal) || uri.StartsWith("/players", StringComparison.Ordinal) => ["/people"],
            _ when uri.StartsWith("/services", StringComparison.Ordinal) => ["/services"],
            _ when uri.StartsWith("/orders", StringComparison.Ordinal) || uri.StartsWith("/admin/orders", StringComparison.Ordinal) => ["/orders", "/admin/orders"],
            _ when uri.StartsWith("/wallet", StringComparison.Ordinal) => ["/wallet"],
            _ => ["/profile"],
        };

        foreach (SidebarLink link in group.Links)
        {
            Assert.Contains(roots, root => link.Href.StartsWith(root, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void People_tabs()
    {
        SidebarGroup group = SidebarMenu.For(Ctx("/people", auth: false))!;

        Assert.Equal("Hráči", group.Title);
        Assert.Equal(
            ["/people", "/people?gender=Women", "/people?gender=Men", "/people?gender=Others", "/people?gender=All"],
            group.Links.Select(l => l.Href));
        Assert.Equal(["Přehled", "Hráčky", "Hráči", "Ostatní", "Všichni"], group.Links.Select(l => l.Label));
        Assert.Equal(["Přehled"], Active(group));
    }

    [Fact]
    public void Query_decides_the_active_tab()
    {
        Assert.Equal(["Hráčky"], Active(SidebarMenu.For(Ctx("/people?gender=Women"))!));
        Assert.Equal(["Hráči"], Active(SidebarMenu.For(Ctx(PlayerPage + "?gender=Men"))!));

        SidebarGroup services = SidebarMenu.For(Ctx("/services?gender=All"))!;
        Assert.Equal("Služby", services.Title);
        Assert.Equal(["Všichni"], Active(services));
        Assert.All(services.Links, l => Assert.StartsWith("/services", l.Href, StringComparison.Ordinal));
    }

    [Fact]
    public void Orders_links()
    {
        SidebarGroup incoming = SidebarMenu.For(Ctx("/orders/incoming"))!;
        Assert.Equal("Objednávky", incoming.Title);
        Assert.Equal(["/orders", "/orders/incoming"], incoming.Links.Select(l => l.Href));
        Assert.Equal(["Objednávky mých služeb"], Active(incoming));

        SidebarGroup admin = SidebarMenu.For(Ctx("/admin/orders", admin: true))!;
        Assert.Contains(admin.Links, l => l is { Href: "/admin/orders", Label: "Nahlášené objednávky", IsActive: true });

        Assert.Null(SidebarMenu.For(Ctx("/orders", auth: false)));
    }

    [Fact]
    public void Wallet_parts()
    {
        SidebarGroup group = SidebarMenu.For(Ctx("/wallet"))!;

        Assert.Equal("Peněženka", group.Title);
        Assert.Equal(["/wallet#balance", "/wallet#history"], group.Links.Select(l => l.Href));
        Assert.Equal(["Zůstatek", "Historie"], group.Links.Select(l => l.Label));
    }

    [Fact]
    public void Profile_header_follows_the_shown_profile()
    {
        UserProfilesView both = Profiles(2)!;

        SidebarGroup player = SidebarMenu.For(Ctx("/profile?type=Player", profiles: both, active: ProfileType.Customer))!;
        Assert.Equal(new SidebarHeader("Hráč", null), player.Header);
        Assert.Contains(player.Links, l => l is { Href: "/profile?type=Player", IsActive: true });
        Assert.DoesNotContain(player.Links, l => l is { Href: "/profile?type=Customer", IsActive: true });

        SidebarGroup customer = SidebarMenu.For(Ctx("/profile", profiles: both, active: ProfileType.Customer))!;
        Assert.Equal(new SidebarHeader("Zák", ImageUrls.For(CustomerImage)), customer.Header);
        Assert.Contains(customer.Links, l => l is { Href: "/profile?type=Customer", IsActive: true });
    }

    [Fact]
    public void Ghost_mode_still_shows_the_profile_the_url_asks_for()
    {
        UserProfilesView ghost = Profiles(2)! with { IsGhostMode = true };

        SidebarGroup group = SidebarMenu.For(Ctx("/profile?type=Player", profiles: ghost, active: ProfileType.Customer))!;

        Assert.Equal("Hráč", group.Header!.DisplayName);
    }

    [Fact]
    public void Profile_parts_per_type()
    {
        UserProfilesView both = Profiles(2)!;

        string[] player = Hrefs(Ctx("/profile?type=Player", profiles: both));
        Assert.Contains("/profile?type=Player#services", player);
        Assert.DoesNotContain(player, h => h.EndsWith("#stats", StringComparison.Ordinal));

        string[] customer = Hrefs(Ctx("/profile?type=Customer", profiles: both));
        Assert.Contains("/profile?type=Customer#stats", customer);
        Assert.DoesNotContain(customer, h => h.EndsWith("#services", StringComparison.Ordinal));
    }

    [Fact]
    public void Missing_profiles_can_be_created()
    {
        SidebarGroup customerOnly = SidebarMenu.For(Ctx("/profile", profiles: Profiles(1)))!;
        Assert.Contains(customerOnly.Links, l => l is { Href: "/profile?create=Player", Label: "Vytvořit profil hráče" });

        UserProfilesView feminine = Profiles(1)! with { GrammaticalGender = GrammaticalGender.Feminine };
        Assert.Contains(SidebarMenu.For(Ctx("/profile", profiles: feminine))!.Links, l => l.Label == "Vytvořit profil hráčky");

        // The customer profile comes with registration; only a player profile can be added on the site.
        Assert.DoesNotContain(Hrefs(Ctx("/profile", profiles: Profiles(2))), h => h.Contains("create=", StringComparison.Ordinal));
        Assert.Null(SidebarMenu.For(Ctx("/profile", profiles: Profiles(0))));
    }

    [Fact]
    public void Settings_parts()
    {
        SidebarGroup both = SidebarMenu.For(Ctx("/profile/settings", profiles: Profiles(2), active: ProfileType.Player))!;
        Assert.Equal("Nastavení", both.Title);
        Assert.Equal(
            ["/profile/settings#account", "/profile/settings#default-profile", "/profile/settings#ghost-mode"],
            both.Links.Select(l => l.Href));
        Assert.Equal(["Účet", "Výchozí profil", "Režim ducha"], both.Links.Select(l => l.Label));
        Assert.Equal("Hráč", both.Header!.DisplayName);

        Assert.DoesNotContain("/profile/settings#default-profile", Hrefs(Ctx("/profile/settings", profiles: Profiles(1))));
    }

    [Fact]
    public void Signing_in_does_not_collapse_the_sidebar_for_later_pages()
    {
        SidebarStateService state = new();

        state.SetSelectedPageFromUri("http://localhost/login");
        state.SetSelectedPageFromUri("http://localhost/people");

        Assert.True(state.IsSidebarOpen);
    }

    [Theory]
    [InlineData("/", "Home")]
    [InlineData("/not-found", "Home")]
    [InlineData("/people", "People")]
    [InlineData(PlayerPage, "People")]
    [InlineData("/services", "Services")]
    [InlineData("/services/players/0195c3a4-0000-7000-8000-000000000000", "Services")]
    [InlineData("/orders", "Orders")]
    [InlineData("/orders/incoming", "Orders")]
    [InlineData("/admin/orders", "Orders")]
    [InlineData("/wallet", "Wallets")]
    [InlineData("/profile", "Profile")]
    [InlineData("/profile/settings", "Profile")]
    [InlineData("/login", "Login")]
    [InlineData("/register", "Register")]
    public void The_section_follows_the_page(string path, string section)
    {
        Assert.Equal(section, SidebarStateService.SectionForPath(path));
    }

    private static SidebarContext Ctx(
        string pathAndQuery,
        bool auth = true,
        bool admin = false,
        UserProfilesView? profiles = null,
        ProfileType active = ProfileType.Customer)
    {
        return new SidebarContext("http://localhost" + pathAndQuery, auth, admin && auth, auth ? profiles : null, active);
    }

    /// <summary>0 = no profile, 1 = customer only, 2 = customer and player.</summary>
    private static UserProfilesView? Profiles(int count)
    {
        return new UserProfilesView(
            Guid.Empty,
            GrammaticalGender.Masculine,
            IsGhostMode: false,
            DefaultProfile: ProfileType.Customer,
            Customer: count >= 1 ? new ProfileSummary(Guid.NewGuid(), "Zák", DateTimeOffset.UnixEpoch, CustomerImage) : null,
            Player: count >= 2 ? new ProfileSummary(Guid.NewGuid(), "Hráč", DateTimeOffset.UnixEpoch, null) : null);
    }

    private static string[] Active(SidebarGroup group)
    {
        return group.Links.Where(l => l.IsActive).Select(l => l.Label).ToArray();
    }

    private static string[] Hrefs(SidebarContext context)
    {
        return SidebarMenu.For(context)!.Links.Select(l => l.Href).ToArray();
    }
}
