using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Shouldly;
using SuperApp.Application.Common.Exceptions;
using SuperApp.Application.Features.Payments;
using SuperApp.Infrastructure.Payments;

namespace SuperApp.Tests.Infrastructure;

/// <summary>Paymob TEST payments for the GitHub Pages demo: only test keys, Paymob's signature, one booking per payment.</summary>
public sealed class PaymobSandboxTests
{
    private const string Hmac = "TESTHMACSECRET";

    private sealed class FakePaymob : HttpMessageHandler
    {
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastBody = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("""{"client_secret":"egy_csk_test_abc","intention_order_id":424242}""", Encoding.UTF8, "application/json"),
            };
        }
    }

    private static (PaymobSandboxClient Client, FakePaymob Fake) Client(string secret = "egy_sk_test_123")
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Payments:PaymobTest:SecretKey"] = secret,
            ["Payments:PaymobTest:PublicKey"] = "egy_pk_test_123",
            ["Payments:PaymobTest:HmacSecret"] = Hmac,
            ["Payments:PaymobTest:IntegrationIds"] = "6083223, 6083224",
            ["Payments:PublicBaseUrl"] = "https://supermalaab.com",
        }).Build();
        var fake = new FakePaymob();
        return (new PaymobSandboxClient(new HttpClient(fake) { BaseAddress = new Uri(PaymobGateway.BaseAddress) }, config), fake);
    }

    /// <summary>The query Paymob adds to the return address, signed like Paymob does.</summary>
    private static Dictionary<string, string> Redirect(string reference, long cents, bool success = true, string secret = Hmac)
    {
        var q = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["amount_cents"] = cents.ToString(), ["created_at"] = "2026-11-30T04:40:00", ["currency"] = "EGP", ["error_occured"] = "false",
            ["has_parent_transaction"] = "false", ["id"] = "9001", ["integration_id"] = "6083223", ["is_3d_secure"] = "true", ["is_auth"] = "false",
            ["is_capture"] = "false", ["is_refunded"] = "false", ["is_standalone_payment"] = "true", ["is_voided"] = "false", ["order"] = "424242",
            ["owner"] = "1", ["pending"] = "false", ["source_data.pan"] = "2346", ["source_data.sub_type"] = "MasterCard", ["source_data.type"] = "card",
            ["success"] = success ? "true" : "false", ["merchant_order_id"] = reference, ["data.message"] = success ? "Approved" : "Declined",
        };
        var signed = string.Concat(PaymobGateway.SignedFields.Select(f => q[f == "order.id" ? "order" : f]));
        q["hmac"] = Convert.ToHexString(HMACSHA512.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(signed))).ToLowerInvariant();
        return q;
    }

    private static readonly SandboxCheckoutRequest Request = new(150, "Booking deposit — Test pitch", "Test Player", "player@example.com", "+20 100 000 0000");

    [Fact]
    public void Live_keys_are_never_used()
    {
        Client("egy_sk_live_123").Client.Configured.ShouldBeFalse();
        Client().Client.Configured.ShouldBeTrue();
    }

    [Fact]
    public async Task A_paid_redirect_confirms_one_booking_only()
    {
        var (client, fake) = Client();
        var service = new PaymobSandboxService(client, new MemoryCache(new MemoryCacheOptions()));
        var started = await service.StartAsync(Request, CancellationToken.None);
        started.CheckoutUrl.ShouldStartWith("https://accept.paymob.com/unifiedcheckout/?publicKey=egy_pk_test_123&clientSecret=");
        using (var sent = JsonDocument.Parse(fake.LastBody!))
        {
            sent.RootElement.GetProperty("amount").GetInt64().ShouldBe(15000);
            sent.RootElement.GetProperty("special_reference").GetString().ShouldBe(started.Reference);
            sent.RootElement.GetProperty("payment_methods").GetArrayLength().ShouldBe(2);
        }

        var result = service.Confirm(Redirect(started.Reference, 15000));
        result.Paid.ShouldBeTrue();
        result.Card.ShouldBe("MasterCard •••• 2346");
        Should.Throw<ConflictException>(() => service.Confirm(Redirect(started.Reference, 15000)));
    }

    [Fact]
    public async Task A_forged_or_changed_redirect_is_refused()
    {
        var (client, _) = Client();
        var service = new PaymobSandboxService(client, new MemoryCache(new MemoryCacheOptions()));
        var started = await service.StartAsync(Request, CancellationToken.None);
        Should.Throw<BadRequestException>(() => service.Confirm(Redirect(started.Reference, 15000, secret: "guess")));
        var tampered = Redirect(started.Reference, 15000);
        tampered["success"] = "true";
        tampered["amount_cents"] = "100";
        Should.Throw<BadRequestException>(() => service.Confirm(tampered));
        Should.Throw<NotFoundException>(() => service.Confirm(Redirect("SBX-UNKNOWN", 15000)));
        service.Confirm(Redirect(started.Reference, 15000, success: false)).Paid.ShouldBeFalse();
    }

    [Fact]
    public async Task The_signed_callback_records_the_result()
    {
        var (client, _) = Client();
        var service = new PaymobSandboxService(client, new MemoryCache(new MemoryCacheOptions()));
        var started = await service.StartAsync(Request, CancellationToken.None);
        service.Status(started.Reference).Pending.ShouldBeTrue();

        var q = Redirect(started.Reference, 15000);
        var obj = new Dictionary<string, object?>
        {
            ["amount_cents"] = 15000, ["created_at"] = q["created_at"], ["currency"] = "EGP", ["error_occured"] = false, ["has_parent_transaction"] = false,
            ["id"] = 9001, ["integration_id"] = 6083223, ["is_3d_secure"] = true, ["is_auth"] = false, ["is_capture"] = false, ["is_refunded"] = false,
            ["is_standalone_payment"] = true, ["is_voided"] = false, ["order"] = new { id = 424242, merchant_order_id = started.Reference }, ["owner"] = 1,
            ["pending"] = false, ["source_data"] = new { pan = "2346", sub_type = "MasterCard", type = "card" }, ["success"] = true,
        };
        var body = JsonSerializer.Serialize(new { type = "TRANSACTION", obj });
        service.Callback(new Dictionary<string, string> { ["hmac"] = "bad" }, body).ShouldBeFalse();
        service.Callback(new Dictionary<string, string> { ["hmac"] = q["hmac"] }, body).ShouldBeTrue();
        service.Status(started.Reference).Paid.ShouldBeTrue();
    }
}
