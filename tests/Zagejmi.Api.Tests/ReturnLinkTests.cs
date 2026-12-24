using Xunit;

using Zagejmi.Api.Services;

namespace Zagejmi.Api.Tests;

/// <summary>
///     Where the visitor goes after signing in: back to the page they came from, never to another site.
/// </summary>
public sealed class ReturnLinkTests
{
    [Theory]
    [InlineData("/players/1?game=valorant&order=2", "/players/1?game=valorant&order=2")]
    [InlineData("/orders", "/orders")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("orders", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/\t/evil.example", "/")]
    [InlineData("javascript:alert(1)", "/")]
    public void Only_addresses_on_this_site_are_followed(string? returnUrl, string expected)
    {
        Assert.Equal(expected, ReturnLink.Safe(returnUrl));
    }

    [Fact]
    public void Sign_in_and_registration_links_carry_the_way_back()
    {
        Assert.Equal("/login?ReturnUrl=%2Fplayers%2F1%3Forder%3D2", ReturnLink.To("/login", "/players/1?order=2"));
        Assert.Equal("/login?registered=1&ReturnUrl=%2Forders", ReturnLink.To("/login?registered=1", "/orders"));
        Assert.Equal("/register", ReturnLink.To("/register", null));
        Assert.Equal("/register", ReturnLink.To("/register", "//evil.example"));
    }
}
