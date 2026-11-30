using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SuperApp.Api.Security;
using SuperApp.Application.Features.Payments;

namespace SuperApp.Api.Controllers;

/// <summary>
/// Paymob TEST payments for the demo site on GitHub Pages (owner, 2026-11-30). Public (the demo has no accounts) and open
/// to the demo's address only (CORS <see cref="Policy"/>). Only test keys work here, so no real money can move.
/// </summary>
[Route("api/v1/paymob-test")]
[AllowAnonymous]
[IgnoreAntiforgeryToken]
[EnableCors(Policy)]
public sealed class PaymobTestController(PaymobSandboxService sandbox) : ApiControllerBase
{
    public const string Policy = "paymob-test";

    /// <summary>{ ready } — whether test payments are set up on the server.</summary>
    [HttpGet("status")]
    public ActionResult<object> Ready() => Ok(new { ready = sandbox.Configured });

    /// <summary>Starts a test payment and returns Paymob’s checkout page. 423 sandbox_off without test keys.</summary>
    [HttpPost("checkout")]
    [EnableRateLimiting(RateLimitPolicies.Write)]
    public async Task<ActionResult<object>> Checkout(SandboxCheckoutRequest body, CancellationToken ct) =>
        Ok(await sandbox.StartAsync(body, ct));

    /// <summary>{ the query Paymob added to the return address } → the signed result. 400 bad_signature, 409 already_used.</summary>
    [HttpPost("confirm")]
    [EnableRateLimiting(RateLimitPolicies.Write)]
    public ActionResult<object> Confirm([FromBody] Dictionary<string, string> query) =>
        Ok(sandbox.Confirm(new Dictionary<string, string>(query, StringComparer.OrdinalIgnoreCase)));

    [HttpGet("payments/{reference}")]
    public ActionResult<object> Status(string reference) => Ok(sandbox.Status(reference));

    /// <summary>Paymob's "transaction processed" callback (signed in ?hmac=). Repeats change nothing.</summary>
    [HttpPost("webhook")]
    [EnableRateLimiting(RateLimitPolicies.Agent)]
    public async Task<ActionResult<object>> Webhook(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(ct);
        var query = Request.Query.ToDictionary(q => q.Key, q => q.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        return Ok(new { received = sandbox.Callback(query, body) }, "Received.");
    }
}
