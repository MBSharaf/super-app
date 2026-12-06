using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SuperApp.Application.Features.Fantasy;
using SuperApp.Application.Features.Football;
using SuperApp.Infrastructure.Football;
using SuperApp.Infrastructure.Persistence.Repositories;

namespace SuperApp.Infrastructure.Fantasy;

/// <summary>
/// Registers the Phase 6 infrastructure (football providers, quota, repositories, the sync schedule) — one call from
/// <c>DependencyInjection.AddInfrastructure</c>. Each competition names its provider (FPL, TheSportsDB, API-FOOTBALL);
/// see <see cref="FootballSources"/>.
/// </summary>
public static class FantasyInfrastructureRegistration
{
    public static IServiceCollection AddFantasyInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<FootballUsageRecorder>();
        AddFootballProviders(services, configuration);
        services.AddScoped<IFootballQuota, FootballQuota>();
        services.AddScoped<IFantasySyncRepository, FantasySyncRepository>();
        services.AddScoped<ICompetitionAdminRepository, CompetitionAdminRepository>();
        services.AddScoped<IFantasyScoringRepository, FantasyScoringRepository>();
        services.AddScoped<IFantasyReader, FantasyReader>();
        services.AddScoped<IFantasyTeamRepository, FantasyTeamRepository>();
        services.AddScoped<IFantasyGroupRepository, FantasyGroupRepository>();
        services.AddScoped<IFantasyLiveRepository, FantasyLiveRepository>();
        services.AddScoped<IFantasyPassRepository, FantasyPassRepository>();
        services.AddScoped<ISponsorRepository, SponsorRepository>();
        services.AddScoped<IPrizeVouchers, PrizeVouchers>();
        services.AddScoped<Application.Features.Content.IMatchesReader, MatchesReader>();
        services.AddScoped<Application.Features.Content.IContentRepository, ContentRepository>();
        services.AddScoped<Application.Features.Content.ILegalHelpRepository, LegalHelpRepository>();
        services.AddScoped<Application.Features.Communities.ICommunityRepository, CommunityRepository>();
        services.AddScoped<Application.Features.Support.ISupportRepository, SupportRepository>();
        RegisterEmails();
        services.AddHostedService<FootballScheduler>();
        services.AddSingleton<LiveClock>();
        services.AddSingleton<FotMobIds>();
        services.AddMemoryCache();
        services.AddScoped<Application.Features.Content.IMatchInsights, MatchInsights>();
        services.AddScoped<MatchAlertSender>();
        services.AddHostedService<LiveScoresJob>();
        return services;
    }

    private static void AddFootballProviders(IServiceCollection services, IConfiguration configuration)
    {
        const string agent = "SuperApp/1.0 (+https://mbsharaf.github.io/super-app/)";
        services.AddScoped<IFootballSources, FootballSources>();
        services.AddScoped<SimulatedFootballData>();
        services.AddHttpClient<ApiFootballClient>(http =>
        {
            http.BaseAddress = new Uri(ApiFootballClient.BaseAddress);
            http.DefaultRequestHeaders.Add("x-apisports-key", configuration["Football:ApiFootball:Key"] ?? string.Empty);
            http.Timeout = TimeSpan.FromSeconds(20);
        });
        services.AddHttpClient<FplFootballData>(http =>
        {
            http.BaseAddress = new Uri(FplFootballData.BaseAddress);
            http.DefaultRequestHeaders.UserAgent.ParseAdd(agent);
            http.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddHttpClient<FotMobLiveFeed>(http =>
        {
            http.BaseAddress = new Uri(FotMobLiveFeed.BaseAddress);
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; SuperMalaab/1.0)");
            http.Timeout = TimeSpan.FromSeconds(20);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
        services.AddTransient<FotMobFootballData>();
        services.AddHttpClient<ApiFootballLiveFeed>(http =>
        {
            http.BaseAddress = new Uri(ApiFootballClient.BaseAddress);
            http.DefaultRequestHeaders.Add("x-apisports-key", configuration["Football:ApiFootball:Key"] ?? string.Empty);
            http.Timeout = TimeSpan.FromSeconds(30);
        });
        // FotMob closed its public API on 2026-12-01: with an API-FOOTBALL key, live scores and results come from there
        services.AddScoped<ILiveDayFeed>(sp => string.IsNullOrWhiteSpace(configuration["Football:ApiFootball:Key"])
            ? sp.GetRequiredService<FotMobLiveFeed>() : sp.GetRequiredService<ApiFootballLiveFeed>());
        services.AddHttpClient<TheSportsDbFootballData>(http =>
        {
            http.BaseAddress = new Uri($"{TheSportsDbFootballData.BaseAddress}{configuration["Football:TheSportsDb:Key"] ?? "123"}/");
            http.DefaultRequestHeaders.UserAgent.ParseAdd(agent);
            http.Timeout = TimeSpan.FromSeconds(30);
        });
    }

    /// <summary>Support emails in Arabic and English: the auto-reply when a ticket opens, and the team's replies.</summary>
    private static void RegisterEmails()
    {
        Email.EmailTemplates.Register("ticket-opened", "en", "We got your message ({code}) — Super Malaab",
            ["Hi {name},", "Thanks for contacting Super Malaab about \"{subject}\".", "Our team replies within 24 hours. You can add details or photos in the chat of ticket {code}."], null);
        Email.EmailTemplates.Register("ticket-opened", "ar", "وصلتنا رسالتك ({code}) — سوبر ملعب",
            ["أهلاً {name}،", "شكراً إنك كلمت سوبر ملعب بخصوص \"{subject}\".", "فريقنا هيرد خلال 24 ساعة. تقدر تضيف تفاصيل أو صور في محادثة التذكرة {code}."], null);
        Email.EmailTemplates.Register("ticket-reply", "en", "{title} — Super Malaab",
            ["Hi {name},", "{body}", "Open ticket {code} in Super Malaab to reply."], null);
        Email.EmailTemplates.Register("ticket-reply", "ar", "رد على تذكرتك {code} — سوبر ملعب",
            ["أهلاً {name}،", "{body}", "افتح التذكرة {code} في سوبر ملعب عشان ترد."], null);
    }
}
