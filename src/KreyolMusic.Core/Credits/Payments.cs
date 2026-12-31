using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KreyolMusic.Core.Credits;

/// <summary>A payment the payment company confirms. Amounts in cents.</summary>
public sealed record PackPayment(Guid OrderId, int AmountCents, string Currency, string Reference);

/// <summary>Sells credit packs on the payment company's own page: card numbers never reach this site.</summary>
public interface IPackPayments
{
    /// <summary>False until the account's keys are set; packs are then not for sale.</summary>
    bool IsReady { get; }

    /// <summary>The address of the page where the fan pays.</summary>
    Task<string> StartAsync(CreditOrder order, string productName, string lang, string returnUrl, string cancelUrl, CancellationToken ct = default);

    /// <summary>The payment behind a checkout, or null when it isn't paid (yet).</summary>
    Task<PackPayment?> FindAsync(string checkoutId, CancellationToken ct = default);

    /// <summary>Reads a message from the payment company. False when it isn't really from it; the payment is null
    /// when the message is about something else.</summary>
    bool TryReadMessage(string body, string? signature, DateTimeOffset now, out PackPayment? payment);
}

public sealed class NoPackPayments : IPackPayments
{
    public bool IsReady => false;
    public Task<string> StartAsync(CreditOrder order, string productName, string lang, string returnUrl, string cancelUrl, CancellationToken ct = default) =>
        throw new InvalidOperationException("Payments are not set up.");
    public Task<PackPayment?> FindAsync(string checkoutId, CancellationToken ct = default) => Task.FromResult<PackPayment?>(null);
    public bool TryReadMessage(string body, string? signature, DateTimeOffset now, out PackPayment? payment) { payment = null; return false; }
}

public sealed class StripeOptions
{
    public const string Section = "Stripe";
    /// <summary>Secret. Set as the environment variable Stripe__SecretKey (sk_… or, better, a restricted rk_… key).</summary>
    public string SecretKey { get; set; } = "";
    /// <summary>Secret. Set as Stripe__WebhookSecret (whsec_…).</summary>
    public string WebhookSecret { get; set; } = "";
    public bool IsSet => !string.IsNullOrWhiteSpace(SecretKey) && !string.IsNullOrWhiteSpace(WebhookSecret);
}

/// <summary>Stripe Checkout (https://docs.stripe.com/checkout/fulfillment) over its HTTP API.</summary>
public sealed class StripePayments(HttpClient http, StripeOptions options) : IPackPayments
{
    /// <summary>Older messages are refused, so a copied one can't be sent again later.</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(5);

    public bool IsReady => true;

    public async Task<string> StartAsync(CreditOrder order, string productName, string lang, string returnUrl, string cancelUrl, CancellationToken ct = default)
    {
        var form = new Dictionary<string, string>
        {
            ["mode"] = "payment",
            ["client_reference_id"] = order.OrderId.ToString(),
            ["line_items[0][quantity]"] = "1",
            ["line_items[0][price_data][currency]"] = "usd",
            ["line_items[0][price_data][unit_amount]"] = order.UsdCents.ToString(CultureInfo.InvariantCulture),
            ["line_items[0][price_data][product_data][name]"] = productName,
            // Stripe has no Haitian Creole: those fans see it in French.
            ["locale"] = lang switch { "ht" => "fr", "en" or "fr" or "es" or "pt" or "zh" or "ja" => lang, _ => "auto" },
            ["success_url"] = returnUrl + "?paid={CHECKOUT_SESSION_ID}",
            ["cancel_url"] = cancelUrl,
        };
        using var request = Request(HttpMethod.Post, "v1/checkout/sessions");
        request.Content = new FormUrlEncodedContent(form);
        request.Headers.Add("Idempotency-Key", order.OrderId.ToString());
        using var doc = await SendAsync(request, ct);
        return doc.RootElement.GetProperty("url").GetString()!;
    }

    public async Task<PackPayment?> FindAsync(string checkoutId, CancellationToken ct = default)
    {
        if (!checkoutId.StartsWith("cs_", StringComparison.Ordinal) || checkoutId.Length > 200
            || !checkoutId.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return null;
        using var request = Request(HttpMethod.Get, "v1/checkout/sessions/" + checkoutId);
        using var doc = await SendAsync(request, ct);
        return Read(doc.RootElement);
    }

    public bool TryReadMessage(string body, string? signature, DateTimeOffset now, out PackPayment? payment)
    {
        payment = null;
        string? sentAt = null;
        var signatures = new List<string>();
        foreach (var part in (signature ?? "").Split(','))
        {
            var at = part.IndexOf('=');
            if (at < 0) continue;
            var (key, value) = (part[..at].Trim(), part[(at + 1)..].Trim());
            if (key == "t") sentAt = value;
            else if (key == "v1") signatures.Add(value);
        }
        if (!long.TryParse(sentAt, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || Math.Abs(now.ToUnixTimeSeconds() - seconds) > MaxAge.TotalSeconds) return false;
        var expected = Encoding.ASCII.GetBytes(Sign(options.WebhookSecret, sentAt!, body));
        if (!signatures.Any(s => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(s), expected))) return false;

        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.GetProperty("type").GetString() is "checkout.session.completed" or "checkout.session.async_payment_succeeded")
            payment = Read(doc.RootElement.GetProperty("data").GetProperty("object"));
        return true;
    }

    public static string Sign(string secret, string sentAt, string body) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(sentAt + "." + body)));

    private static PackPayment? Read(JsonElement session)
    {
        static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return Text(session, "payment_status") == "paid" && Guid.TryParse(Text(session, "client_reference_id"), out var order)
               && session.TryGetProperty("amount_subtotal", out var amount) && amount.TryGetInt32(out var cents)
            ? new PackPayment(order, cents, Text(session, "currency") ?? "", Text(session, "payment_intent") ?? Text(session, "id") ?? "")
            : null;
    }

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new("Bearer", options.SecretKey);
        return request;
    }

    private async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await http.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (response.IsSuccessStatusCode) return JsonDocument.Parse(body);
        string? code = null;
        try { using var d = JsonDocument.Parse(body); code = d.RootElement.GetProperty("error").GetProperty("type").GetString(); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { }
        throw new HttpRequestException($"Stripe refused the request ({(int)response.StatusCode} {code}).");
    }
}
