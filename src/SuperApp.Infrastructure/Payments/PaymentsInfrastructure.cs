using SuperApp.Application.Abstractions.Notifications;
using SuperApp.Application.Features.Shop.Orders;
using SuperApp.Domain.Entities.Shop;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SuperApp.Application.Abstractions.Services;
using SuperApp.Application.Features.Payments;
using SuperApp.Domain.Entities.Auth;
using SuperApp.Domain.Entities.Bookings;
using SuperApp.Domain.Entities.Money;
using SuperApp.Domain.Enums;
using SuperApp.Infrastructure.Persistence;

namespace SuperApp.Infrastructure.Payments;

public sealed class PaymentRepository(AppDbContext db) : IPaymentRepository
{
    private const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public async Task<string> NewCodeAsync(CancellationToken ct)
    {
        while (true)
        {
            var code = "PY-" + new string(Enumerable.Range(0, 8).Select(_ => Letters[RandomNumberGenerator.GetInt32(Letters.Length)]).ToArray());
            if (!await db.Set<Payment>().AnyAsync(p => p.Code == code, ct) && !db.Set<Payment>().Local.Any(p => p.Code == code))
            {
                return code;
            }
        }
    }

    public void Add(Payment payment) => db.Set<Payment>().Add(payment);

    public Task<Payment?> FindAsync(string code, CancellationToken ct) => db.Set<Payment>().FirstOrDefaultAsync(p => p.Code == code, ct);

    public Task<Payment?> FindByKeyAsync(string idempotencyKey, CancellationToken ct) =>
        db.Set<Payment>().FirstOrDefaultAsync(p => p.IdempotencyKey == idempotencyKey, ct);

    public async Task<IReadOnlyList<InstaPayQueueItem>> InstaPayQueueAsync(string status, CancellationToken ct)
    {
        var q = db.Set<Payment>().Where(p => p.Provider == InstaPayService.Provider);
        q = status switch
        {
            "waiting" => q.Where(p => p.Status == PaymentStatus.Pending && p.RawWebhookJson != null),
            "unsent" => q.Where(p => p.Status == PaymentStatus.Pending && p.RawWebhookJson == null),
            _ => q,
        };
        var rows = await q.OrderByDescending(p => p.CreatedAt).Take(200)
            .Join(db.Set<User>(), p => p.PayerUserId, u => u.Id, (p, u) => new { p, u.FullName, u.Email, u.PhoneNumber }).ToListAsync(ct);
        return rows.Select(r =>
        {
            var c = InstaPayClaim.Read(r.p);
            return new InstaPayQueueItem(r.p.Code, r.p.Purpose.ToString(), r.p.Amount, r.p.Status.ToString(), r.FullName, r.Email ?? string.Empty,
                r.PhoneNumber ?? string.Empty, r.p.CreatedAt, c.Reference, c.Sender, c.SubmittedAt, c.Note);
        }).ToList();
    }
}

public sealed class PayerDirectory(AppDbContext db) : IPayerDirectory
{
    public async Task<(string Name, string Email, string Phone)> FindAsync(Guid userId, CancellationToken ct)
    {
        var u = await db.Set<User>().Where(x => x.Id == userId).Select(x => new { x.FullName, x.Email, x.PhoneNumber }).FirstAsync(ct);
        return (u.FullName, u.Email ?? string.Empty, u.PhoneNumber ?? string.Empty);
    }
}

/// <summary>
/// Every minute: bookings still waiting for their payment 15 minutes after they were made are cancelled, their hours freed
/// and the payment marked failed. Off in the "Testing" environment (tests call <see cref="RunOnceAsync"/>).
/// </summary>
public sealed class AwaitingPaymentExpiry(IServiceScopeFactory scopes, IHostEnvironment environment, ILogger<AwaitingPaymentExpiry> logger) : BackgroundService
{
    public static readonly TimeSpan PayWithin = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (environment.IsEnvironment("Testing"))
        {
            return;
        }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Expiring unpaid bookings failed; trying again shortly.");
            }
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<IClock>().UtcNow;
        var (cut, instaCut) = (now - PayWithin, now - InstaPayService.PayWithin);
        var late = await db.Set<Booking>().Include(b => b.Payment)
            .Where(b => b.Status == BookingStatus.AwaitingPayment && (b.Payment == null || b.Payment.Provider != InstaPayService.Provider
                ? b.CreatedAt <= cut
                : b.Payment.RawWebhookJson == null && b.CreatedAt <= instaCut)).OrderBy(x => x.Id).Take(100).ToListAsync(ct);
        foreach (var b in late)
        {
            b.Status = BookingStatus.CancelledByCustomer;
            b.CancelledAt = now;
            if (b.Payment is { Status: PaymentStatus.Pending or PaymentStatus.Created } p)
            {
                p.Status = PaymentStatus.Failed;
            }
        }
        await db.SaveChangesAsync(ct);
        var ids = late.Select(b => b.Id).ToList();
        await db.Set<BookingSlot>().Where(s => ids.Contains(s.BookingId)).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsActive, false), ct);
        // Tournament teams whose entry fee was never paid give their spot back
        var teams = await db.Set<TournamentTeam>().Include(t => t.Payment)
            .Where(t => t.Status == TournamentTeamStatus.Registered && t.Payment != null && t.Payment.Status == PaymentStatus.Pending
                && (t.Payment.Provider != InstaPayService.Provider ? t.Payment.CreatedAt <= cut : t.Payment.RawWebhookJson == null && t.Payment.CreatedAt <= instaCut)).OrderBy(x => x.Id).Take(100).ToListAsync(ct);
        foreach (var t in teams)
        {
            t.Status = TournamentTeamStatus.Withdrawn;
            t.Payment!.Status = PaymentStatus.Failed;
        }
        var requests = await db.Set<GameRequest>().Include(r => r.Payment)
            .Where(r => r.Status != GameRequestStatus.Withdrawn && r.Payment != null && r.Payment.Status == PaymentStatus.Pending
                && (r.Payment.Provider != InstaPayService.Provider ? r.Payment.CreatedAt <= cut : r.Payment.RawWebhookJson == null && r.Payment.CreatedAt <= instaCut)).OrderBy(x => x.Id).Take(100).ToListAsync(ct);
        foreach (var r in requests)
        {
            r.Status = GameRequestStatus.Withdrawn;
            r.Payment!.Status = PaymentStatus.Failed;
        }
        await db.SaveChangesAsync(ct);
        return late.Count + teams.Count + requests.Count + await ExpireOrdersAsync(scope.ServiceProvider, db, now, ct);
    }

    /// <summary>Store orders still not paid: called off, the stock and the code use given back, the customer told.</summary>
    private static async Task<int> ExpireOrdersAsync(IServiceProvider services, AppDbContext db, DateTime now, CancellationToken ct)
    {
        var orders = await db.Set<Order>().Include(o => o.Items).Include(o => o.Fulfilments).Include(o => o.Payment)
            .Where(o => o.Status == OrderStatus.Placed && (o.Payment == null || o.Payment.Provider != InstaPayService.Provider
                ? o.CreatedAt <= now - PayWithin
                : o.Payment.RawWebhookJson == null && o.CreatedAt <= now - InstaPayService.PayWithin)).OrderBy(o => o.Id).Take(100).ToListAsync(ct);
        foreach (var o in orders)
        {
            MyOrdersService.Cancel(o, [], "Not paid in time");
            if (o.Payment is { Status: PaymentStatus.Pending or PaymentStatus.Created } p)
            {
                p.Status = PaymentStatus.Failed;
            }
        }
        await db.SaveChangesAsync(ct);
        var repository = services.GetRequiredService<IOrderRepository>();
        var notifier = services.GetRequiredService<INotifier>();
        foreach (var o in orders)
        {
            await repository.RestockAsync(o.Items.Where(i => i.ProductVariantId is not null).Select(i => (i.ProductVariantId!.Value, i.Qty)).ToList(), ct);
            await repository.ReleasePromoAsync(o.Id, ct);
            await notifier.NotifyUserAsync(o.CustomerId, new NotificationMessage(NotificationCategory.Orders, $"Order {o.Code} called off",
                "It was not paid within 15 minutes, so the items went back on sale.", $"#/order/{o.Code}", NotificationTone.Warning), ct);
        }
        return orders.Count;
    }
}

public static class PaymentsInfrastructure
{
    /// <summary>
    /// Which gateway takes payments. <c>Payments:Mode</c> (PAYMENTS__MODE) = paymob | instapay | simulated picks one; when it is
    /// empty: Paymob if its secret key is set, else InstaPay if the account is set, else simulated. Switching back from
    /// InstaPay to Paymob is only this setting and a restart.
    /// </summary>
    public static string GatewayMode(IConfiguration configuration)
    {
        var paymob = !string.IsNullOrWhiteSpace(configuration["Payments:Paymob:SecretKey"]);
        var instapay = new InstaPaySettings(configuration).Configured;
        return (configuration["Payments:Mode"] ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "paymob" when paymob => "paymob",
            "instapay" when instapay => "instapay",
            "simulated" => "simulated",
            _ => paymob ? "paymob" : instapay ? "instapay" : "simulated",
        };
    }

    /// <summary>Paymob TEST payments for the GitHub Pages demo (owner, 2026-11-30); separate from the live gateway above.</summary>
    private static void AddPaymobSandbox(IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddScoped<PaymobSandboxService>();
        services.AddHttpClient<IPaymobSandboxClient, PaymobSandboxClient>(http =>
        {
            http.BaseAddress = new Uri(PaymobGateway.BaseAddress);
            http.Timeout = TimeSpan.FromSeconds(20);
        });
    }

    public static IServiceCollection AddPayments(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddScoped<IPayerDirectory, PayerDirectory>();
        services.AddSingleton<IInstaPaySettings, InstaPaySettings>();
        services.AddScoped<InstaPayService>();
        AddPaymobSandbox(services);
        var mode = GatewayMode(configuration);
        if (mode == "instapay")
        {
            services.AddSingleton<IPaymentGateway, InstaPayGateway>();
        }
        else if (mode == "paymob")
        {
            services.AddHttpClient<IPaymentGateway, PaymobGateway>(http =>
            {
                http.BaseAddress = new Uri(PaymobGateway.BaseAddress);
                http.Timeout = TimeSpan.FromSeconds(20);
            });
        }
        else
        {
            services.AddSingleton<IPaymentGateway, SimulatedGateway>();
        }
        services.AddScoped<SuperApp.Application.Features.Money.IMoneyStore, MoneyStore>();
        services.AddSingleton<SuperApp.Application.Features.Money.IMoneyDocuments, MoneyDocuments>();
        services.AddScoped<SuperApp.Application.Features.Money.IPayoutStore, PayoutStore>();
        services.AddScoped<SuperApp.Application.Features.Money.IRevenueReader, RevenueReader>();
        services.AddScoped<SuperApp.Application.Features.Money.ILoyaltyStore, LoyaltyStore>();
        services.AddScoped<SuperApp.Application.Features.Money.IPartnerCodeStore, LoyaltyStore>();
        services.AddSingleton<MoneyReleaseJob>();
        services.AddHostedService(sp => sp.GetRequiredService<MoneyReleaseJob>());
        services.AddSingleton<AwaitingPaymentExpiry>();
        services.AddHostedService(sp => sp.GetRequiredService<AwaitingPaymentExpiry>());
        return services;
    }
}
