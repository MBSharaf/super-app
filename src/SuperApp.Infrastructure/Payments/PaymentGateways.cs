using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SuperApp.Application.Features.Payments;

namespace SuperApp.Infrastructure.Payments;

/// <summary>Used while no gateway keys are in .env: every payment is paid at once, nothing leaves the server.</summary>
public sealed class SimulatedGateway : IPaymentGateway
{
    public string Provider => "simulated";

    public bool IsSimulated => true;

    public Task<GatewaySession> StartAsync(GatewayStart request, CancellationToken ct) =>
        Task.FromResult(new GatewaySession(request.ReturnPath, request.MerchantRef));

    public GatewayEvent? VerifyWebhook(IReadOnlyDictionary<string, string> query, string body) => null;

    public Task<string> RefundAsync(string transactionId, decimal amount, CancellationToken ct) => Task.FromResult($"sim-refund-{transactionId}");
}

/// <summary>
/// Paymob (accept.paymob.com), Intention API + Unified Checkout. Keys from .env: <c>PAYMENTS__PAYMOB__SECRETKEY</c>,
/// <c>__PUBLICKEY</c>, <c>__HMACSECRET</c> and <c>__INTEGRATIONIDS</c> (comma list: card, wallet…). Callback URL to set in the
/// Paymob dashboard: <c>{Payments:PublicBaseUrl}/api/v1/webhooks/payments/paymob</c> ("Transaction processed callback").
/// </summary>
public sealed class PaymobGateway(HttpClient http, IConfiguration configuration, ILogger<PaymobGateway>? logger = null) : IPaymentGateway
{
    public const string BaseAddress = "https://accept.paymob.com/";

    /// <summary>The transaction fields Paymob signs, in its order (HMAC-SHA512 of their values joined).</summary>
    private static readonly string[] SignedFields =
    [
        "amount_cents", "created_at", "currency", "error_occured", "has_parent_transaction", "id", "integration_id", "is_3d_secure",
        "is_auth", "is_capture", "is_refunded", "is_standalone_payment", "is_voided", "order.id", "owner", "pending",
        "source_data.pan", "source_data.sub_type", "source_data.type", "success",
    ];

    public string Provider => "paymob";

    public bool IsSimulated => false;

    private string Setting(string key) => configuration[$"Payments:Paymob:{key}"] ?? string.Empty;

    /// <summary>The site's address with a trailing slash: Site:PublicUrl when set (https://supermalaab.com/), else {site}/super-app/.</summary>
    private string SitePage(string site)
    {
        var url = configuration["Site:PublicUrl"];
        return string.IsNullOrWhiteSpace(url) ? $"{site}/super-app/" : url.TrimEnd('/') + "/";
    }

    public async Task<GatewaySession> StartAsync(GatewayStart request, CancellationToken ct)
    {
        var site = (configuration["Payments:PublicBaseUrl"] ?? "https://localhost:7254").TrimEnd('/');
        var cents = (long)Math.Round(request.Amount * 100);
        var names = (request.PayerName.Trim() + " -").Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var body = new
        {
            amount = cents, currency = "EGP",
            payment_methods = Setting("IntegrationIds").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(int.Parse).ToArray(),
            items = new[] { new { name = request.Description.Length > 50 ? request.Description[..50] : request.Description, amount = cents, description = request.Description, quantity = 1 } },
            billing_data = new { first_name = names[0], last_name = names[1].Trim(), email = request.PayerEmail, phone_number = string.IsNullOrEmpty(request.PayerPhone) ? "NA" : request.PayerPhone,
                apartment = "NA", street = "NA", building = "NA", floor = "NA", city = "NA", country = "EG" },
            special_reference = request.MerchantRef,
            notification_url = $"{site}/api/v1/webhooks/payments/paymob",
            redirection_url = $"{SitePage(site)}{request.ReturnPath}",
        };
        using var message = new HttpRequestMessage(HttpMethod.Post, "v1/intention/") { Content = JsonContent.Create(body) };
        message.Headers.TryAddWithoutValidation("Authorization", $"Token {Setting("SecretKey")}");
        using var response = await http.SendAsync(message, ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Paymob refused the payment ({(int)response.StatusCode}): {(json.Length > 300 ? json[..300] : json)}");
        }
        using var doc = JsonDocument.Parse(json);
        var secret = doc.RootElement.GetProperty("client_secret").GetString();
        var order = doc.RootElement.TryGetProperty("intention_order_id", out var o) ? o.ToString() : request.MerchantRef;
        return new GatewaySession($"{BaseAddress}unifiedcheckout/?publicKey={Uri.EscapeDataString(Setting("PublicKey"))}&clientSecret={Uri.EscapeDataString(secret!)}", order);
    }

    /// <summary>A body that is not Paymob's JSON is treated like a bad signature (null → 400), never a server error.</summary>
    public GatewayEvent? VerifyWebhook(IReadOnlyDictionary<string, string> query, string body)
    {
        try
        {
            return Verify(query, body);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private GatewayEvent? Verify(IReadOnlyDictionary<string, string> query, string body)
    {
        if (string.IsNullOrEmpty(Setting("HmacSecret")))
        {
            return null;
        }
        using var doc = JsonDocument.Parse(body);
        if (!TryTransaction(doc.RootElement, query, out var obj, out var hmac))
        {
            return null;
        }
        var signed = string.Concat(SignedFields.Select(f => Value(obj, f)));
        var expected = Convert.ToHexString(HMACSHA512.HashData(Encoding.UTF8.GetBytes(Setting("HmacSecret")), Encoding.UTF8.GetBytes(signed))).ToLowerInvariant();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(hmac.ToLowerInvariant())))
        {
            // No secret or card data here: the signed values (card shown as its last 4) and the shape, to see what Paymob signed
            logger?.LogWarning("Paymob callback signature mismatch: keys={Keys} hmacInQuery={InQuery} hmacLength={Length} order={OrderKind} matches={Matches} signed={Signed}",
                string.Join(',', doc.RootElement.EnumerateObject().Select(p => p.Name)), query.ContainsKey("hmac"), hmac.Length,
                obj.TryGetProperty("order", out var o) ? o.ValueKind.ToString() : "missing", Candidates(doc.RootElement, obj, signed, hmac), signed);
            return null;
        }
        var merchantRef = obj.TryGetProperty("order", out var order) && order.ValueKind == JsonValueKind.Object
            && order.TryGetProperty("merchant_order_id", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : string.Empty;
        if (merchantRef.Length == 0)
        {
            merchantRef = Value(doc.RootElement, "intention.special_reference");   // the Intention callback names our ref there too
        }
        return new GatewayEvent(merchantRef, Value(obj, "order.id"), Value(obj, "id"), Value(obj, "success") == "true", Value(obj, "pending") == "true",
            obj.GetProperty("amount_cents").GetInt64() / 100m, body);
    }

    /// <summary>Diagnostics only: which other way of signing (key × message × hash) gives Paymob's value. Names, never values.</summary>
    private string Candidates(JsonElement root, JsonElement obj, string signed, string hmac)
    {
        var keys = new Dictionary<string, string> { ["hmacSecret"] = Setting("HmacSecret"), ["secretKey"] = Setting("SecretKey"), ["publicKey"] = Setting("PublicKey") };
        var messages = new Dictionary<string, string> { ["fields"] = signed, ["transactionJson"] = obj.GetRawText(), ["body"] = root.ToString() };
        foreach (var name in new[] { "intention", "paymob_request_id", "partner_digest" })
        {
            if (root.TryGetProperty(name, out var v))
            {
                messages[name] = v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : v.GetRawText();
            }
        }
        messages["requestId+txId"] = Value(root, "paymob_request_id") + Value(obj, "id");
        var found = new List<string>();
        foreach (var (k, key) in keys.Where(k => k.Value.Length > 0))
        {
            foreach (var (m, message) in messages)
            {
                var data = Encoding.UTF8.GetBytes(message);
                var hex512 = Convert.ToHexString(HMACSHA512.HashData(Encoding.UTF8.GetBytes(key), data));
                var hex256 = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), data));
                if (hex512.Equals(hmac, StringComparison.OrdinalIgnoreCase)) found.Add($"{k}/{m}/sha512");
                if (hex256.Equals(hmac, StringComparison.OrdinalIgnoreCase)) found.Add($"{k}/{m}/sha256");
            }
        }
        return found.Count == 0 ? "none" : string.Join(',', found);
    }

    /// <summary>
    /// The transaction and its signature from either callback shape: the classic <c>{ type: "TRANSACTION", obj }</c> with
    /// <c>?hmac=</c>, or the Intention API's <c>{ transaction, intention, hmac, … }</c> (signature in the query or the body).
    /// </summary>
    internal static bool TryTransaction(JsonElement root, IReadOnlyDictionary<string, string> query, out JsonElement obj, out string hmac)
    {
        obj = default;
        hmac = query.TryGetValue("hmac", out var q) ? q : string.Empty;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }
        if (root.TryGetProperty("obj", out var classic) && classic.ValueKind == JsonValueKind.Object)
        {
            obj = classic;
            var isTransaction = !root.TryGetProperty("type", out var type) || type.GetString() == "TRANSACTION";
            return isTransaction && hmac.Length > 0;
        }
        if (!root.TryGetProperty("transaction", out var transaction) || transaction.ValueKind != JsonValueKind.Object)
        {
            return false;
        }
        obj = transaction;
        if (hmac.Length == 0 && root.TryGetProperty("hmac", out var inBody) && inBody.ValueKind == JsonValueKind.String)
        {
            hmac = inBody.GetString() ?? string.Empty;
        }
        return hmac.Length > 0;
    }

    public async Task<string> RefundAsync(string transactionId, decimal amount, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/acceptance/void_refund/refund")
        {
            Content = JsonContent.Create(new { transaction_id = transactionId, amount_cents = (long)Math.Round(amount * 100) }),
        };
        request.Headers.TryAddWithoutValidation("Authorization", $"Token {Setting("SecretKey")}");
        using var response = await http.SendAsync(request, ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Paymob refused the refund ({(int)response.StatusCode}).");
        }
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("id", out var id) ? id.ToString() : transactionId;
    }

    /// <summary>A field as Paymob signs it: booleans lower-case, null as empty, nested fields by dot path.</summary>
    internal static string Value(JsonElement obj, string path)
    {
        var e = obj;
        if (path == "order.id" && obj.TryGetProperty("order", out var order) && order.ValueKind is JsonValueKind.Number or JsonValueKind.String)
        {
            return order.ValueKind == JsonValueKind.String ? order.GetString() ?? string.Empty : order.GetRawText();   // the order sent as its id
        }
        foreach (var part in path.Split('.'))
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(part, out e))
            {
                return string.Empty;
            }
        }
        return e.ValueKind switch
        {
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
            JsonValueKind.String => e.GetString() ?? string.Empty,
            _ => e.GetRawText(),
        };
    }
}

/// <summary>The owner's InstaPay account from the server settings (<c>PAYMENTS__INSTAPAY__ADDRESS</c>, <c>PAYMENTS__INSTAPAY__LINK</c>).</summary>
public sealed class InstaPaySettings(IConfiguration configuration) : IInstaPaySettings
{
    public string Address => (configuration["Payments:InstaPay:Address"] ?? string.Empty).Trim();

    /// <summary>Only an https ipn.eg link is shown to payers (it opens the InstaPay app on the phone).</summary>
    public string Link
    {
        get
        {
            var link = (configuration["Payments:InstaPay:Link"] ?? string.Empty).Trim();
            return Uri.TryCreate(link, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host is "ipn.eg" or "www.ipn.eg" ? link : string.Empty;
        }
    }

    public bool Configured => Address.Length > 0 && Link.Length > 0;
}

/// <summary>
/// Manual InstaPay (until Paymob): nothing is paid here. The payer is sent to the site's InstaPay page, sends the money to the
/// owner's account and types the transaction number; a team member confirms it (<see cref="InstaPayService"/>). Refunds are
/// made by hand by the refunds team, so <see cref="RefundAsync"/> always leaves them Requested.
/// </summary>
public sealed class InstaPayGateway(IConfiguration configuration) : IPaymentGateway
{
    public string Provider => InstaPayService.Provider;

    public bool IsSimulated => false;

    public Task<GatewaySession> StartAsync(GatewayStart request, CancellationToken ct)
    {
        var url = configuration["Site:PublicUrl"];
        var site = string.IsNullOrWhiteSpace(url) ? "/super-app/" : url.TrimEnd('/') + "/";
        var code = request.MerchantRef.Split('.')[0];
        var next = Uri.EscapeDataString(request.ReturnPath.TrimStart('#'));
        return Task.FromResult(new GatewaySession($"{site}pay/{code}?next={next}", request.MerchantRef));
    }

    public GatewayEvent? VerifyWebhook(IReadOnlyDictionary<string, string> query, string body) => null;

    public Task<string> RefundAsync(string transactionId, decimal amount, CancellationToken ct) =>
        throw new InvalidOperationException("InstaPay refunds are made by hand.");
}
