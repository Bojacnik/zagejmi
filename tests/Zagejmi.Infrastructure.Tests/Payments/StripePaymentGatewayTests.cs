using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Xunit;

using Zagejmi.Application.Wallets.TopUps;
using Zagejmi.Domain.Wallets;
using Zagejmi.Infrastructure.Payments;

namespace Zagejmi.Infrastructure.Tests.Payments;

public sealed class StripePaymentGatewayTests
{
    private const string WebhookSecret = "whsec_only-for-this-test";

    private static readonly TopUp Bought = new()
    {
        Id = new Guid("0193fc00-0000-7000-8000-000000000001"),
        CustomerProfileId = Guid.CreateVersion7(),
        Goins = 250,
        CreatedAt = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("", true, false, false)]
    [InlineData("sk_test_x", true, true, false)]
    [InlineData("rk_test_x", true, true, false)]
    [InlineData("sk_test_x", false, false, true)]
    [InlineData("sk_live_x", true, false, true)]
    [InlineData("sk_live_x", false, false, true)]
    [InlineData("nonsense", true, false, true)]
    public void Only_a_test_key_in_development_turns_top_ups_on(string key, bool isDevelopment, bool available, bool problem)
    {
        StripeAccess access = StripeAccess.Check(key, isDevelopment);

        Assert.Equal(available, access.IsAvailable);
        Assert.Equal(problem, access.Problem is not null);
    }

    [Fact]
    public async Task Opening_asks_for_the_exact_price_once_per_top_up()
    {
        FakeStripe stripe = new() { ["/v1/checkout/sessions"] = """{"id":"cs_1","url":"https://checkout.example.test/cs_1"}""" };

        PaymentPage page = await Gateway(stripe).OpenAsync(Bought, "https://z.test/ok", "https://z.test/no", Ct);

        Assert.Equal(new PaymentPage("cs_1", new Uri("https://checkout.example.test/cs_1")), page);
        (HttpRequestMessage request, string body) = Assert.Single(stripe.Requests);
        Assert.Equal("Bearer sk_test_x", request.Headers.Authorization!.ToString());
        Assert.Equal([$"top-up-{Bought.Id}"], request.Headers.GetValues("Idempotency-Key"));
        string form = WebUtility.UrlDecode(body);
        Assert.Contains("[unit_amount]=25000&", form, StringComparison.Ordinal);
        Assert.Contains("[currency]=czk&", form, StringComparison.Ordinal);
        Assert.Contains($"client_reference_id={Bought.Id}&", form, StringComparison.Ordinal);
        Assert.Contains("success_url=https://z.test/ok&", form, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("unpaid", "open", TopUpStatus.Open)]
    [InlineData("unpaid", "complete", TopUpStatus.Open)]
    [InlineData("unpaid", "expired", TopUpStatus.Expired)]
    public async Task Unpaid_pages_have_no_payment(string payment, string status, TopUpStatus expected)
    {
        FakeStripe stripe = new() { ["/v1/checkout/sessions/cs_1"] = Session(payment, status, "null") };

        Assert.Equal(new PaymentState(expected, false, "czk", 25_000, null, 0), await Gateway(stripe).GetAsync("cs_1", Ct));
    }

    [Theory]
    [InlineData("needs_response", 15_000)]
    [InlineData("under_review", 15_000)]
    [InlineData("lost", 15_000)]
    [InlineData("won", 5_000)]
    [InlineData("warning_needs_response", 5_000)]
    public async Task Returned_money_is_refunds_and_disputes_that_took_it(string dispute, long returned)
    {
        FakeStripe stripe = new()
        {
            ["/v1/checkout/sessions/cs_1"] = Session(
                "paid", "complete", """{"id":"pi_1","latest_charge":{"amount_refunded":5000,"disputed":true}}"""),
            ["/v1/disputes"] = $$"""{"data":[{"status":"{{dispute}}","amount":10000}]}""",
        };

        Assert.Equal(new PaymentState(TopUpStatus.Paid, false, "czk", 25_000, "pi_1", returned), await Gateway(stripe).GetAsync("cs_1", Ct));
    }

    [Fact]
    public async Task Errors_do_not_repeat_what_stripe_says_about_the_key()
    {
        FakeStripe stripe = new()
        {
            Status = HttpStatusCode.Unauthorized,
            ["/v1/checkout/sessions/cs_1"] = """{"error":{"type":"invalid_request_error","message":"Invalid API Key provided: sk_test_x"}}""",
        };

        PaymentGatewayException error = await Assert.ThrowsAsync<PaymentGatewayException>(() => Gateway(stripe).GetAsync("cs_1", Ct));

        Assert.Contains("401", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("sk_test_x", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Signed_messages_name_the_top_up_or_the_payment()
    {
        StripePaymentGateway gateway = Gateway([]);
        string paid = $$$$"""{"type":"checkout.session.completed","data":{"object":{"client_reference_id":"{{{{Bought.Id}}}}","payment_intent":"pi_1"}}}""";
        const string refunded = """{"type":"charge.refunded","data":{"object":{"payment_intent":"pi_1"}}}""";
        const string other = """{"type":"customer.created","data":{"object":{"id":"cus_1"}}}""";

        Assert.Equal(new PaymentNotice(Bought.Id, null), gateway.ReadNotice(paid, Sign(paid)));
        Assert.Equal(new PaymentNotice(null, "pi_1"), gateway.ReadNotice(refunded, Sign(refunded)));
        Assert.Equal(new PaymentNotice(null, null), gateway.ReadNotice(other, Sign(other)));
    }

    [Fact]
    public void Messages_without_a_fresh_signature_are_refused()
    {
        StripePaymentGateway gateway = Gateway([]);
        const string body = """{"type":"charge.refunded","data":{"object":{"payment_intent":"pi_1"}}}""";

        Assert.Null(gateway.ReadNotice(body, null));
        Assert.Null(gateway.ReadNotice(body, "nonsense"));
        Assert.Null(gateway.ReadNotice(body + " ", Sign(body)));
        Assert.Null(gateway.ReadNotice(body, Sign(body, secret: "whsec_other")));
        Assert.Null(gateway.ReadNotice(body, Sign(body, age: TimeSpan.FromMinutes(6))));
        Assert.Null(Gateway([], webhookSecret: string.Empty).ReadNotice(body, Sign(body, secret: string.Empty)));
    }

    private static string Session(string payment, string status, string intent) =>
        $$$"""{"id":"cs_1","payment_status":"{{{payment}}}","status":"{{{status}}}","livemode":false,"currency":"czk","amount_total":25000,"payment_intent":{{{intent}}} }""";

    private static string Sign(string body, string secret = WebhookSecret, TimeSpan age = default)
    {
        long time = (DateTimeOffset.UtcNow - age).ToUnixTimeSeconds();
        byte[] hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{time}.{body}"));
        return $"t={time},v1={Convert.ToHexStringLower(hash)},v0=old";
    }

    private static StripePaymentGateway Gateway(FakeStripe stripe, string webhookSecret = WebhookSecret) => new(
        new HttpClient(stripe) { BaseAddress = new Uri("https://api.stripe.example.test/") },
        Options.Create(new StripeOptions { SecretKey = "sk_test_x", WebhookSecret = webhookSecret }),
        StripeAccess.Check("sk_test_x", isDevelopment: true),
        TimeProvider.System);

    private sealed class FakeStripe : HttpMessageHandler, IEnumerable<string>
    {
        private readonly Dictionary<string, string> answers = [];

        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        public string this[string path]
        {
            set => this.answers[path] = value;
        }

        public void Add(string path) => this.answers[path] = "{}";

        public IEnumerator<string> GetEnumerator() => this.answers.Keys.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this.GetEnumerator();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests.Add((request, request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(this.Status) { Content = new StringContent(this.answers[request.RequestUri!.AbsolutePath]) };
        }
    }
}
