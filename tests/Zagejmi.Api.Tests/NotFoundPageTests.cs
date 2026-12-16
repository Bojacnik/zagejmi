using System.Net;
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
///     An address without a page answers 404 with a page that says so and leads back, not an empty body.
/// </summary>
public sealed class NotFoundPageTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/dashboard")]
    [InlineData("/people/all")]
    public async Task An_unknown_address_shows_the_not_found_page_with_status_404(string path)
    {
        await using PagesFactory factory = new();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync(path, Ct);
        string html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("Stránka nenalezena", html, System.StringComparison.Ordinal);
        Assert.Contains("href=\"/\"", html, System.StringComparison.Ordinal);
    }

    /// <summary>
    ///     The real application without background services (no database needed to render a static page).
    /// </summary>
    private sealed class PagesFactory : WebApplicationFactory<UserController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
        }
    }
}
