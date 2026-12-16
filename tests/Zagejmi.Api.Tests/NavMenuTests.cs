using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

using Xunit;

using Zagejmi.Api.Controllers;

namespace Zagejmi.Api.Tests;

/// <summary>
///     The nav bar links carry real addresses, so they open in a new tab and work before the circuit connects.
/// </summary>
public sealed class NavMenuTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Nav_bar_links_point_at_their_pages()
    {
        await using PagesFactory factory = new();
        using HttpClient client = factory.CreateClient();

        // Any page has the nav bar; the not-found page needs no database.
        using HttpResponseMessage response = await client.GetAsync(new Uri("/not-found", UriKind.Relative), Ct);
        string html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Contains("href=\"/people\"", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/services\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"#\"", html, StringComparison.Ordinal);
    }

    private sealed class PagesFactory : WebApplicationFactory<UserController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
        }
    }
}
