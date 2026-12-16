using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

using Microsoft.AspNetCore.Components;

using Xunit;

using Zagejmi.Api.Services;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The sidebar's links per section: every one must open a real page, and each audience sees only what it can use.
/// </summary>
public sealed class SidebarMenuTests
{
    private static readonly string[] Sections = ["Home", "People", "Services", "Orders", "Wallets", "Profile"];

    public static TheoryData<string, bool, bool> AllAudiences()
    {
        TheoryData<string, bool, bool> data = new();
        foreach (string section in Sections)
        {
            data.Add(section, false, false);
            data.Add(section, true, false);
            data.Add(section, true, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllAudiences))]
    public void Every_sidebar_link_opens_an_existing_page(string section, bool isAuthenticated, bool isAdmin)
    {
        SidebarGroup? group = SidebarMenu.For(section, isAuthenticated, isAdmin);

        Assert.NotNull(group);
        Assert.NotEmpty(group.Links);
        foreach (SidebarLink link in group.Links)
        {
            Assert.True(PageExists(link.Href), $"Sidebar link '{link.Label}' ({link.Href}) in {section} has no page.");
        }
    }

    [Fact]
    public void Settings_has_its_own_page()
    {
        Assert.True(PageExists("/profile/settings"));
    }

    [Fact]
    public void Login_and_register_have_no_sidebar()
    {
        Assert.Null(SidebarMenu.For("Login", isAuthenticated: false, isAdmin: false));
        Assert.Null(SidebarMenu.For("Register", isAuthenticated: false, isAdmin: false));
    }

    [Fact]
    public void Home_offers_sign_up_to_visitors_and_account_shortcuts_to_signed_in_users()
    {
        string[] visitor = Hrefs("Home", isAuthenticated: false);
        string[] member = Hrefs("Home", isAuthenticated: true);

        Assert.Contains("/register", visitor);
        Assert.DoesNotContain("/orders", visitor);
        Assert.Contains("/orders", member);
        Assert.Contains("/wallet", member);
        Assert.DoesNotContain("/register", member);
    }

    [Fact]
    public void Only_admins_see_the_reported_orders()
    {
        Assert.DoesNotContain("/admin/orders", Hrefs("Orders", isAuthenticated: true));
        Assert.Contains("/admin/orders", Hrefs("Orders", isAuthenticated: true, isAdmin: true));
    }

    [Fact]
    public void Offering_services_needs_an_account()
    {
        Assert.DoesNotContain("/profile", Hrefs("Services", isAuthenticated: false));
        Assert.Contains("/profile", Hrefs("Services", isAuthenticated: true));
    }

    [Theory]
    [InlineData("/", "Home")]
    [InlineData("/not-found", "Home")]
    [InlineData("/people", "People")]
    [InlineData("/players/0195c3a4-0000-7000-8000-000000000000", "People")]
    [InlineData("/services", "Services")]
    [InlineData("/services/players/0195c3a4-0000-7000-8000-000000000000", "Services")]
    [InlineData("/orders", "Orders")]
    [InlineData("/orders/incoming", "Orders")]
    [InlineData("/admin/orders", "Orders")]
    [InlineData("/wallet", "Wallets")]
    [InlineData("/profile", "Profile")]
    [InlineData("/login", "Login")]
    [InlineData("/register", "Register")]
    public void The_section_follows_the_page(string path, string section)
    {
        Assert.Equal(section, SidebarStateService.SectionForPath(path));
    }

    private static string[] Hrefs(string section, bool isAuthenticated, bool isAdmin = false)
    {
        return SidebarMenu.For(section, isAuthenticated, isAdmin)!.Links.Select(l => l.Href).ToArray();
    }

    private static bool PageExists(string href)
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
