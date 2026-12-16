using System;
using System.Linq;

using Xunit;

using Zagejmi.Api.Services;
using Zagejmi.Application.Profiles.GetUserProfiles;
using Zagejmi.Domain.Auth;
using Zagejmi.Domain.Profiles;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The nav bar switches between the main pages; the profile and settings are reached from the user menu.
/// </summary>
public sealed class NavbarMenuTests
{
    private static readonly Guid PlayerImage = Guid.Parse("0195c3a4-0000-7000-8000-0000000000bb");

    [Fact]
    public void Signed_in_users_get_the_main_pages_without_profil()
    {
        Assert.Equal(["/", "/people", "/services", "/orders", "/wallet"], NavbarMenu.Items(isAuthenticated: true).Select(i => i.Href));
        Assert.Equal(["Domů", "Hráči", "Služby", "Objednávky", "Peněženka"], NavbarMenu.Items(isAuthenticated: true).Select(i => i.Label));
    }

    [Fact]
    public void Visitors_get_the_public_pages()
    {
        Assert.Equal(["/", "/people", "/services"], NavbarMenu.Items(isAuthenticated: false).Select(i => i.Href));
    }

    [Fact]
    public void Every_nav_bar_and_user_menu_link_opens_a_page()
    {
        Assert.All(NavbarMenu.Items(isAuthenticated: true), i => Assert.True(RouteCheck.PageExists(i.Href), i.Href));
        Assert.Equal(["/profile", "/profile/settings"], NavbarMenu.UserMenu.Select(l => l.Href));
        Assert.Equal(["Profil", "Nastavení"], NavbarMenu.UserMenu.Select(l => l.Label));
        Assert.All(NavbarMenu.UserMenu, l => Assert.True(RouteCheck.PageExists(l.Href), l.Href));
    }

    [Fact]
    public void Identity_is_the_active_profile()
    {
        SidebarHeader identity = NavbarMenu.Identity(View(customer: true, player: true), ProfileType.Player, "ucet");

        Assert.Equal(new SidebarHeader("Hráč", ImageUrls.For(PlayerImage)), identity);
    }

    [Fact]
    public void Identity_falls_back_to_the_profile_the_user_has()
    {
        Assert.Equal("Hráč", NavbarMenu.Identity(View(customer: false, player: true), ProfileType.Customer, "ucet").DisplayName);
    }

    [Fact]
    public void Identity_without_profiles_is_the_account()
    {
        Assert.Equal(new SidebarHeader("ucet", null), NavbarMenu.Identity(View(customer: false, player: false), ProfileType.Customer, "ucet"));
        Assert.Equal(new SidebarHeader("ucet", null), NavbarMenu.Identity(null, ProfileType.Customer, "ucet"));
        Assert.Equal("Účet", NavbarMenu.Identity(null, ProfileType.Customer, null).DisplayName);
    }

    [Theory]
    [InlineData("navtest", "N")]
    [InlineData("  žofie ", "Ž")]
    [InlineData("", "?")]
    [InlineData("   ", "?")]
    public void Initial_never_fails(string name, string expected)
    {
        Assert.Equal(expected, NavbarMenu.Initial(name));
    }

    private static UserProfilesView View(bool customer, bool player)
    {
        return new UserProfilesView(
            Guid.Empty,
            GrammaticalGender.Masculine,
            IsGhostMode: false,
            DefaultProfile: ProfileType.Customer,
            Customer: customer ? new ProfileSummary(Guid.NewGuid(), "Zák", DateTimeOffset.UnixEpoch, null) : null,
            Player: player ? new ProfileSummary(Guid.NewGuid(), "Hráč", DateTimeOffset.UnixEpoch, PlayerImage) : null);
    }
}
