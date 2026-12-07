using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Shouldly;
using SuperApp.Infrastructure.Payments;

namespace SuperApp.Tests.Infrastructure;

/// <summary>Paymob's "transaction processed" callback is accepted in both shapes it is sent in, and only when signed with our HMAC secret.</summary>
public sealed class PaymobCallbackTests
{
    private const string Secret = "hmac-secret";

    private static readonly PaymobGateway Gateway = new(new HttpClient(),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Payments:Paymob:HmacSecret"] = Secret }).Build());

    private static Dictionary<string, object?> Transaction(bool success) => new Dictionary<string, object?>
    {
        ["id"] = 585736114L, ["pending"] = false, ["amount_cents"] = 19600L, ["success"] = success, ["is_auth"] = false, ["is_capture"] = false,
        ["is_standalone_payment"] = true, ["is_voided"] = false, ["is_refunded"] = false, ["is_3d_secure"] = true, ["integration_id"] = 6083223,
        ["has_parent_transaction"] = false, ["owner"] = 42, ["created_at"] = "2026-12-01T16:15:00.000000", ["currency"] = "EGP",
        ["error_occured"] = false, ["order"] = new { id = 667509367, merchant_order_id = "PAY-ABC123.1764598500" },
        ["source_data"] = new { pan = "2346", sub_type = "MasterCard", type = "card" },
    };

    private static string Sign(bool success, string secret = Secret)
    {
        var signed = "196002026-12-01T16:15:00.000000EGPfalsefalse5857361146083223truefalsefalsefalsetruefalse66750936742false2346MasterCardcard"
            + (success ? "true" : "false");
        return Convert.ToHexString(HMACSHA512.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(signed))).ToLowerInvariant();
    }

    [Fact]
    public void The_classic_shape_signed_in_the_query_is_accepted()
    {
        var body = JsonSerializer.Serialize(new { type = "TRANSACTION", obj = Transaction(true) });
        var e = Gateway.VerifyWebhook(new Dictionary<string, string> { ["hmac"] = Sign(true) }, body);
        e.ShouldNotBeNull();
        e.MerchantRef.ShouldBe("PAY-ABC123.1764598500");
        e.Success.ShouldBeTrue();
        e.Amount.ShouldBe(196m);
    }

    [Fact]
    public void The_intention_shape_signed_in_the_body_is_accepted()
    {
        var body = JsonSerializer.Serialize(new { paymob_request_id = "r1", intention = new { id = "pi_1" }, hmac = Sign(false), transaction = Transaction(false), partner_digest = "d" });
        var e = Gateway.VerifyWebhook(new Dictionary<string, string>(), body);
        e.ShouldNotBeNull();
        e.TransactionId.ShouldBe("585736114");
        e.Success.ShouldBeFalse();
    }

    [Fact]
    public void A_wrong_or_missing_signature_is_refused_in_both_shapes()
    {
        var intention = JsonSerializer.Serialize(new { hmac = Sign(true, "other"), transaction = Transaction(true) });
        Gateway.VerifyWebhook(new Dictionary<string, string>(), intention).ShouldBeNull();
        var unsigned = JsonSerializer.Serialize(new { transaction = Transaction(true) });
        Gateway.VerifyWebhook(new Dictionary<string, string>(), unsigned).ShouldBeNull();
        var classic = JsonSerializer.Serialize(new { type = "TRANSACTION", obj = Transaction(true) });
        Gateway.VerifyWebhook(new Dictionary<string, string>(), classic).ShouldBeNull();
        Gateway.VerifyWebhook(new Dictionary<string, string> { ["hmac"] = "abc" }, "[1,2]").ShouldBeNull();
    }
}
