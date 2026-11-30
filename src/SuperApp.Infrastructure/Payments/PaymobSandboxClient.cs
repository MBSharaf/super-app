using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SuperApp.Application.Features.Payments;

namespace SuperApp.Infrastructure.Payments;

/// <summary>
/// Paymob with the TEST account only, for the demo site on GitHub Pages. Keys from the server's .env (never in git):
/// <c>PAYMENTS__PAYMOBTEST__SECRETKEY</c> (must start with egy_sk_test_), <c>__PUBLICKEY</c>, <c>__HMACSECRET</c>,
/// <c>__INTEGRATIONIDS</c> (card,wallet) and <c>__RETURNURL</c> (default https://mbsharaf.github.io/super-app/).
/// Callback: <c>{Payments:PublicBaseUrl}/api/v1/paymob-test/webhook</c>. It never touches the live payments.
/// </summary>
public sealed class PaymobSandboxClient(HttpClient http, IConfiguration configuration) : IPaymobSandboxClient
{
    public const string DefaultReturnUrl = "https://mbsharaf.github.io/super-app/";

    private string Setting(string key) => (configuration[$"Payments:PaymobTest:{key}"] ?? string.Empty).Trim();

    public bool Configured =>
        Setting("SecretKey").StartsWith("egy_sk_test_", StringComparison.Ordinal) && Setting("PublicKey").StartsWith("egy_pk_test_", StringComparison.Ordinal)
        && Setting("HmacSecret").Length > 0 && IntegrationIds().Length > 0;

    private int[] IntegrationIds() =>
        Setting("IntegrationIds").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var id) ? id : 0).Where(id => id > 0).ToArray();

    public async Task<(string CheckoutUrl, string OrderId)> CreateAsync(string reference, SandboxCheckoutRequest request, CancellationToken ct)
    {
        var site = (configuration["Payments:PublicBaseUrl"] ?? "https://supermalaab.com").TrimEnd('/');
        var returnUrl = Setting("ReturnUrl") is { Length: > 0 } r ? r : DefaultReturnUrl;
        var cents = (long)Math.Round(request.Amount * 100);
        var names = (request.Name.Trim() + " -").Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var item = request.Description.Trim();
        var body = new
        {
            amount = cents, currency = "EGP", payment_methods = IntegrationIds(),
            items = new[] { new { name = item.Length > 50 ? item[..50] : item, amount = cents, description = item, quantity = 1 } },
            billing_data = new { first_name = names[0], last_name = names[1].Trim(), email = request.Email.Trim(),
                phone_number = string.IsNullOrWhiteSpace(request.Phone) ? "NA" : request.Phone.Replace(" ", string.Empty),
                apartment = "NA", street = "NA", building = "NA", floor = "NA", city = "NA", country = "EG" },
            special_reference = reference,
            notification_url = $"{site}/api/v1/paymob-test/webhook",
            redirection_url = returnUrl,
        };
        using var message = new HttpRequestMessage(HttpMethod.Post, "v1/intention/") { Content = JsonContent.Create(body) };
        message.Headers.TryAddWithoutValidation("Authorization", $"Token {Setting("SecretKey")}");
        using var response = await http.SendAsync(message, ct);
        var json = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Paymob (test) refused the payment ({(int)response.StatusCode}): {(json.Length > 300 ? json[..300] : json)}");
        }
        using var doc = JsonDocument.Parse(json);
        var secret = doc.RootElement.GetProperty("client_secret").GetString()!;
        var order = doc.RootElement.TryGetProperty("intention_order_id", out var o) ? o.ToString() : string.Empty;
        return ($"{PaymobGateway.BaseAddress}unifiedcheckout/?publicKey={Uri.EscapeDataString(Setting("PublicKey"))}&clientSecret={Uri.EscapeDataString(secret)}", order);
    }

    /// <summary>The redirect signs the same fields as the callback, with the order id under "order".</summary>
    public SandboxTransaction? VerifyRedirect(IReadOnlyDictionary<string, string> query)
    {
        string Q(string key) => query.TryGetValue(key, out var v) ? v : string.Empty;
        var signed = string.Concat(PaymobGateway.SignedFields.Select(f => Q(f == "order.id" ? "order" : f)));
        if (!Matches(signed, Q("hmac")) || !decimal.TryParse(Q("amount_cents"), out var cents))
        {
            return null;
        }
        return new SandboxTransaction(Q("merchant_order_id"), Q("order"), Q("id"), Q("success") == "true", Q("pending") == "true", cents / 100m,
            Card(Q("source_data.sub_type"), Q("source_data.pan")), Q("data.message"));
    }

    public SandboxTransaction? VerifyCallback(IReadOnlyDictionary<string, string> query, string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("obj", out var obj) || doc.RootElement.TryGetProperty("type", out var type) && type.GetString() != "TRANSACTION")
            {
                return null;
            }
            var signed = string.Concat(PaymobGateway.SignedFields.Select(f => PaymobGateway.Value(obj, f)));
            if (!Matches(signed, query.TryGetValue("hmac", out var h) ? h : string.Empty))
            {
                return null;
            }
            return new SandboxTransaction(PaymobGateway.Value(obj, "order.merchant_order_id"), PaymobGateway.Value(obj, "order.id"), PaymobGateway.Value(obj, "id"),
                PaymobGateway.Value(obj, "success") == "true", PaymobGateway.Value(obj, "pending") == "true", obj.GetProperty("amount_cents").GetInt64() / 100m,
                Card(PaymobGateway.Value(obj, "source_data.sub_type"), PaymobGateway.Value(obj, "source_data.pan")), PaymobGateway.Value(obj, "data.message"));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    private bool Matches(string signed, string hmac)
    {
        var secret = Setting("HmacSecret");
        if (secret.Length == 0 || hmac.Length == 0)
        {
            return false;
        }
        var expected = Convert.ToHexString(HMACSHA512.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(signed))).ToLowerInvariant();
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(hmac.ToLowerInvariant()));
    }

    private static string Card(string type, string pan) =>
        string.Join(' ', new[] { type, pan.Length > 0 ? $"•••• {(pan.Length > 4 ? pan[^4..] : pan)}" : string.Empty }.Where(s => s.Length > 0));
}
