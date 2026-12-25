using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Options;

using Zagejmi.Application;
using Zagejmi.Application.Wallets.TopUps;
using Zagejmi.Domain.Wallets;

namespace Zagejmi.Infrastructure.Payments;

/// <summary>
///     Takes payments on Stripe's hosted payment page (Checkout). Card details never reach this application.
/// </summary>
public sealed class StripePaymentGateway : IPaymentGateway
{
    // Pinned, so a change of the account's default version cannot change the answers.
    private const string ApiVersion = "2026-12-16.endive";

    // Stripe's minimum is 30 minutes; the rest covers a clock that is a little off.
    private static readonly TimeSpan PageLifetime = TimeSpan.FromMinutes(35);

    private static readonly TimeSpan SignatureTolerance = TimeSpan.FromMinutes(5);

    // While a dispute runs, and after losing it, Stripe has taken the money. Inquiries ("warning_*") take nothing.
    private static readonly HashSet<string> DisputesWithoutMoneyTaken =
        ["won", "prevented", "warning_needs_response", "warning_under_review", "warning_closed"];

    private readonly HttpClient http;
    private readonly StripeOptions options;
    private readonly TimeProvider clock;

    /// <summary>
    ///     Initializes a new instance of the <see cref="StripePaymentGateway" /> class.
    /// </summary>
    /// <param name="http">The HTTP client.</param>
    /// <param name="options">The Stripe access.</param>
    /// <param name="access">Whether the access may be used.</param>
    /// <param name="clock">The clock.</param>
    public StripePaymentGateway(HttpClient http, IOptions<StripeOptions> options, StripeAccess access, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(access);
        this.http = http;
        this.options = options.Value;
        this.clock = clock;
        this.IsAvailable = access.IsAvailable;
    }

    /// <inheritdoc />
    public bool IsAvailable { get; }

    /// <inheritdoc />
    public async Task<PaymentPage> OpenAsync(
        TopUp topUp,
        string paidUrl,
        string cancelledUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(topUp);
        Dictionary<string, string> form = new()
        {
            ["mode"] = "payment",
            ["locale"] = "cs",
            ["payment_method_types[0]"] = "card",
            ["client_reference_id"] = topUp.Id.ToString(),
            ["line_items[0][quantity]"] = "1",
            ["line_items[0][price_data][currency]"] = SyncTopUpHandler.Currency,
            ["line_items[0][price_data][unit_amount]"] = topUp.PriceHalere.ToString(CultureInfo.InvariantCulture),
            ["line_items[0][price_data][product_data][name]"] = $"Zagejmi: {CzechText.Goins(topUp.Goins)}",
            ["success_url"] = paidUrl,
            ["cancel_url"] = cancelledUrl,
            ["expires_at"] = (topUp.CreatedAt + PageLifetime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        };

        using HttpRequestMessage request = new(HttpMethod.Post, "v1/checkout/sessions") { Content = new FormUrlEncodedContent(form) };
        request.Headers.Add("Idempotency-Key", $"top-up-{topUp.Id}");
        using JsonDocument session = await this.SendAsync(request, cancellationToken);
        string? id = Text(session.RootElement, "id");
        return id is not null && Uri.TryCreate(Text(session.RootElement, "url"), UriKind.Absolute, out Uri? url)
            ? new PaymentPage(id, url)
            : throw new PaymentGatewayException("Stripe returned a payment page without an address.");
    }

    /// <inheritdoc />
    public async Task<PaymentState> GetAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        using JsonDocument document = await this.GetJsonAsync(
            $"v1/checkout/sessions/{Uri.EscapeDataString(sessionId)}?expand[]=payment_intent.latest_charge",
            cancellationToken);
        JsonElement session = document.RootElement;

        TopUpStatus status = (Text(session, "payment_status"), Text(session, "status")) switch
        {
            ("paid", _) => TopUpStatus.Paid,
            (_, "expired") => TopUpStatus.Expired,
            _ => TopUpStatus.Open,
        };
        string? paymentId = null;
        long returned = 0;
        if (status == TopUpStatus.Paid && Child(session, "payment_intent") is { } payment)
        {
            paymentId = Text(payment, "id");
            if (Child(payment, "latest_charge") is { } charge)
            {
                returned = Number(charge, "amount_refunded");
                if (charge.TryGetProperty("disputed", out JsonElement disputed) && disputed.ValueKind == JsonValueKind.True)
                {
                    returned += await this.GetDisputedAsync(paymentId, cancellationToken);
                }
            }
        }

        return new PaymentState(
            status,
            session.TryGetProperty("livemode", out JsonElement live) && live.ValueKind == JsonValueKind.True,
            Text(session, "currency") ?? string.Empty,
            Number(session, "amount_total"),
            paymentId,
            returned);
    }

    /// <inheritdoc />
    public PaymentNotice? ReadNotice(string body, string? signature)
    {
        if (!this.IsAvailable || string.IsNullOrEmpty(this.options.WebhookSecret) || !this.IsSigned(body, signature))
        {
            return null;
        }

        try
        {
            using JsonDocument message = JsonDocument.Parse(body);
            if (Child(message.RootElement, "data") is not { } data || Child(data, "object") is not { } subject)
            {
                return new PaymentNotice(null, null);
            }

            string type = Text(message.RootElement, "type") ?? string.Empty;
            bool isSession = type.StartsWith("checkout.session.", StringComparison.Ordinal);
            bool isReturn = type.StartsWith("charge.", StringComparison.Ordinal);
            return new PaymentNotice(
                isSession && Guid.TryParse(Text(subject, "client_reference_id"), out Guid topUpId) ? topUpId : null,
                isReturn ? Text(subject, "payment_intent") : null);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonElement? Child(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out JsonElement child)
        && child.ValueKind == JsonValueKind.Object
            ? child
            : null;

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt64() : 0;

    // Only the kind of the error: the message may quote a part of the key.
    private static string ErrorOf(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            return Child(document.RootElement, "error") is { } error
                ? $"{Text(error, "type")} {Text(error, "code")} {Text(error, "param")}".Trim()
                : "no details";
        }
        catch (JsonException)
        {
            return "no details";
        }
    }

    private async Task<long> GetDisputedAsync(string? paymentId, CancellationToken cancellationToken)
    {
        using JsonDocument disputes = await this.GetJsonAsync(
            $"v1/disputes?limit=100&payment_intent={Uri.EscapeDataString(paymentId ?? string.Empty)}",
            cancellationToken);
        return disputes.RootElement.GetProperty("data").EnumerateArray()
            .Where(d => !DisputesWithoutMoneyTaken.Contains(Text(d, "status") ?? string.Empty))
            .Sum(d => Number(d, "amount"));
    }

    private async Task<JsonDocument> GetJsonAsync(string path, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, path);
        return await this.SendAsync(request, cancellationToken);
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!this.IsAvailable)
        {
            throw new PaymentGatewayException("Stripe is turned off.");
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", this.options.SecretKey);
        request.Headers.Add("Stripe-Version", ApiVersion);
        try
        {
            using HttpResponseMessage response = await this.http.SendAsync(request, cancellationToken);
            string body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new PaymentGatewayException($"Stripe answered {(int)response.StatusCode}: {ErrorOf(body)}");
            }

            return JsonDocument.Parse(body);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new PaymentGatewayException("Stripe could not be reached.", ex);
        }
    }

    // https://docs.stripe.com/webhooks/signature: "t=<seconds>,v1=<HMAC-SHA256 of 't.body'>", several v1 while a secret is replaced.
    private bool IsSigned(string body, string? signature)
    {
        string[][] parts = [.. (signature ?? string.Empty).Split(',').Select(p => p.Trim().Split('=', 2)).Where(p => p.Length == 2)];
        string? time = parts.FirstOrDefault(p => p[0] == "t")?[1];
        if (!long.TryParse(time, NumberStyles.None, CultureInfo.InvariantCulture, out long seconds)
            || Math.Abs(this.clock.GetUtcNow().ToUnixTimeSeconds() - seconds) > SignatureTolerance.TotalSeconds)
        {
            return false;
        }

        byte[] expected = Encoding.ASCII.GetBytes(Convert.ToHexStringLower(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(this.options.WebhookSecret),
            Encoding.UTF8.GetBytes($"{time}.{body}"))));
        return parts.Any(p => p[0] == "v1" && CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(p[1])));
    }
}
