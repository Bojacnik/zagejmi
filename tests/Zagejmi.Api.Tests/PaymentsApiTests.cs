using System;
using System.Net;
using System.Net.Http;
using System.Text;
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
using Zagejmi.Application.Wallets.TopUps;

namespace Zagejmi.Api.Tests;

public sealed class PaymentsApiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Messages_that_stripe_did_not_sign_are_refused()
    {
        await using PagesFactory factory = new();
        using HttpClient client = factory.CreateClient();
        using StringContent body = new("""{"type":"charge.refunded"}""", Encoding.UTF8, "application/json");

        using HttpResponseMessage response = await client.PostAsync(new Uri("/api/v1/payments/stripe", UriKind.Relative), body, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Testing")]
    public async Task A_test_key_does_not_turn_top_ups_on_outside_development(string environment)
    {
        await using PagesFactory factory = new(environment);

        Assert.False(factory.Services.GetRequiredService<IPaymentGateway>().IsAvailable);
    }

    private sealed class PagesFactory(string environment = "Testing") : WebApplicationFactory<UserController>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("Stripe:SecretKey", "sk_test_only-for-this-test");
            builder.UseSetting("Stripe:WebhookSecret", "whsec_only-for-this-test");

            // Production insists on real secrets.
            builder.UseSetting("Jwt:Key", Convert.ToBase64String(Guid.NewGuid().ToByteArray()) + Guid.NewGuid());
            builder.UseSetting("Auth:Secrets:Zagejmi:Pepper", $"{Guid.NewGuid()}{Guid.NewGuid()}");
            builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
        }
    }
}
