using System.Security.Cryptography;
using FluentValidation;
using Microsoft.Extensions.Caching.Memory;
using SuperApp.Application.Common.Exceptions;

namespace SuperApp.Application.Features.Payments;

/// <summary>
/// { amount (EGP), description, name, email, phone } — a card or wallet payment on Paymob's TEST account, started by the
/// demo site on GitHub Pages (owner, 2026-11-30: the payment gateway team tests Paymob there before the real launch).
/// </summary>
public sealed record SandboxCheckoutRequest(decimal Amount, string Description, string Name, string Email, string Phone);

/// <summary>Where to send the payer (Paymob's checkout page) and the reference to check the result with.</summary>
public sealed record SandboxCheckout(string Reference, string CheckoutUrl, decimal Amount);

/// <summary>A payment's result, read only from data Paymob signed (redirect or callback).</summary>
public sealed record SandboxResult(string Reference, bool Paid, bool Pending, string TransactionId, string OrderId, decimal Amount, string Card, string Message);

/// <summary>A payment Paymob confirmed, as its signed data says.</summary>
public sealed record SandboxTransaction(string Reference, string OrderId, string TransactionId, bool Success, bool Pending, decimal Amount, string Card, string Message);

/// <summary>Paymob's API with the TEST keys (<c>Payments:PaymobTest:*</c>). Live keys are refused (never configured).</summary>
public interface IPaymobSandboxClient
{
    /// <summary>True only when TEST keys are set (secret key egy_sk_test_…), so no real money can ever move here.</summary>
    bool Configured { get; }

    /// <summary>Creates a payment intention; returns Paymob's checkout page and its order id.</summary>
    Task<(string CheckoutUrl, string OrderId)> CreateAsync(string reference, SandboxCheckoutRequest request, CancellationToken ct);

    /// <summary>The query Paymob adds when it sends the payer back; null when the hmac is wrong.</summary>
    SandboxTransaction? VerifyRedirect(IReadOnlyDictionary<string, string> query);

    /// <summary>Paymob's "transaction processed" callback; null when the hmac is wrong.</summary>
    SandboxTransaction? VerifyCallback(IReadOnlyDictionary<string, string> query, string body);
}

internal sealed class SandboxCheckoutValidator : AbstractValidator<SandboxCheckoutRequest>
{
    public SandboxCheckoutValidator()
    {
        RuleFor(x => x.Amount).InclusiveBetween(1, PaymobSandboxService.MaxAmount).WithMessage($"Amount must be 1 to {PaymobSandboxService.MaxAmount} EGP.");
        RuleFor(x => x.Description).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Name).NotEmpty().MinimumLength(2).MaximumLength(80);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(120);
        RuleFor(x => x.Phone).Matches(@"^\+?[0-9 ]{0,20}$").WithMessage("Use digits only.");
    }
}

/// <summary>
/// Test payments for the demo site. The server keeps the keys and checks Paymob's signature; the browser only gets the
/// checkout page and the signed result. Every payment it started is remembered for 6 hours, and its result can be used to
/// confirm one booking only (a reload or a copied link can't confirm a second one).
/// </summary>
public sealed class PaymobSandboxService(IPaymobSandboxClient paymob, IMemoryCache cache)
{
    public const decimal MaxAmount = 50_000;
    private static readonly TimeSpan Keep = TimeSpan.FromHours(6);

    private sealed class Started(decimal amount)
    {
        public decimal Amount { get; } = amount;
        public SandboxTransaction? Result { get; set; }
        public bool Used { get; set; }
    }

    public bool Configured => paymob.Configured;

    public async Task<SandboxCheckout> StartAsync(SandboxCheckoutRequest request, CancellationToken ct)
    {
        Ensure();
        var reference = "SBX-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
        var amount = decimal.Round(request.Amount, 2);
        var (url, orderId) = await paymob.CreateAsync(reference, request with { Amount = amount }, ct);
        var started = new Started(amount);
        cache.Set(Key(reference), started, Keep);
        cache.Set(OrderKey(orderId), reference, Keep);
        return new SandboxCheckout(reference, url, amount);
    }

    /// <summary>The payer is back from Paymob: checks the signed query and returns the result (once per payment).</summary>
    public SandboxResult Confirm(IReadOnlyDictionary<string, string> query)
    {
        Ensure();
        var tx = paymob.VerifyRedirect(query) ?? throw new BadRequestException("Paymob's signature doesn't match. The payment wasn't confirmed.", "bad_signature");
        var (reference, started) = Find(tx);
        started.Result = tx;
        if (tx.Success && !tx.Pending)
        {
            if (started.Used)
            {
                throw new ConflictException("This payment was already used for a booking.", "already_used");
            }
            started.Used = true;
        }
        return Result(reference, started, tx);
    }

    /// <summary>Paymob's server-to-server callback. A wrong signature or an unknown payment changes nothing.</summary>
    public bool Callback(IReadOnlyDictionary<string, string> query, string body)
    {
        var tx = Configured ? paymob.VerifyCallback(query, body) : null;
        if (tx is null)
        {
            return false;
        }
        var reference = Lookup(tx);
        if (reference is null || !cache.TryGetValue(Key(reference), out Started? started) || started is null)
        {
            return false;
        }
        started.Result = tx;
        return true;
    }

    /// <summary>What Paymob said about a payment so far (from its callback), without using it up.</summary>
    public SandboxResult Status(string reference)
    {
        Ensure();
        if (!cache.TryGetValue(Key(reference), out Started? started) || started is null)
        {
            throw new NotFoundException("Payment not found.");
        }
        var tx = started.Result;
        return tx is null
            ? new SandboxResult(reference, false, true, string.Empty, string.Empty, started.Amount, string.Empty, "Waiting for Paymob.")
            : Result(reference, started, tx);
    }

    private void Ensure()
    {
        if (!paymob.Configured)
        {
            throw new FeatureDisabledException("Paymob test payments aren't set up on the server yet.", "sandbox_off");
        }
    }

    private (string Reference, Started Started) Find(SandboxTransaction tx)
    {
        var reference = Lookup(tx);
        if (reference is null || !cache.TryGetValue(Key(reference), out Started? started) || started is null)
        {
            throw new NotFoundException("This payment wasn't started here, or it is older than 6 hours.");
        }
        if (started.Amount != tx.Amount)
        {
            throw new BadRequestException("The amount paid doesn't match the booking.", "amount_mismatch");
        }
        return (reference, started);
    }

    private string? Lookup(SandboxTransaction tx) =>
        tx.Reference.StartsWith("SBX-", StringComparison.Ordinal) ? tx.Reference
        : cache.TryGetValue(OrderKey(tx.OrderId), out string? r) ? r : null;

    private static SandboxResult Result(string reference, Started started, SandboxTransaction tx) =>
        new(reference, tx.Success && !tx.Pending, tx.Pending, tx.TransactionId, tx.OrderId, started.Amount, tx.Card,
            tx.Success ? "Paid." : string.IsNullOrWhiteSpace(tx.Message) ? "The payment was declined." : tx.Message);

    private static string Key(string reference) => $"paymob-sbx:{reference}";

    private static string OrderKey(string orderId) => $"paymob-sbx-order:{orderId}";
}
