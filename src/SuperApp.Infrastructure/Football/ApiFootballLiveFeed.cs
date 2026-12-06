using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SuperApp.Domain.Enums;

namespace SuperApp.Infrastructure.Football;

/// <summary>Every match of a day, with score, status and clock: the live scores job pairs them with our fixtures by names.</summary>
public interface ILiveDayFeed
{
    /// <summary>True for FotMob: its match and league ids are kept for the match centre (stats, line-ups, tables).</summary>
    bool KeepsFotMobIds { get; }

    /// <summary>How often the job may call while a match is on (each call costs one request of a daily quota).</summary>
    TimeSpan LiveEvery { get; }

    Task<IReadOnlyList<LiveMatch>> DayAsync(DateOnly day, CancellationToken ct);
}

/// <summary>
/// API-FOOTBALL's day list (<c>fixtures?date=</c>, one call for every league of the day). Used for live scores and results
/// once <c>FOOTBALL__APIFOOTBALL__KEY</c> is set, because FotMob closed its public API on 2026-12-01 (every call → 401).
/// Each call's quota headers go to the CEO usage bar. <c>Football:ApiFootball:LiveEveryMinutes</c> spaces the calls
/// while matches are on (default 5: the free plan allows about 100 calls a day).
/// </summary>
public sealed class ApiFootballLiveFeed(HttpClient http, FootballUsageRecorder usage, IConfiguration configuration) : ILiveDayFeed
{
    private static readonly HashSet<string> Playing = ["1H", "HT", "2H", "ET", "BT", "P", "SUSP", "INT", "LIVE"];
    private static readonly HashSet<string> Over = ["FT", "AET", "PEN", "AWD", "WO"];

    public bool KeepsFotMobIds => false;

    public TimeSpan LiveEvery => TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Football:ApiFootball:LiveEveryMinutes", 5), 1, 60));

    public async Task<IReadOnlyList<LiveMatch>> DayAsync(DateOnly day, CancellationToken ct)
    {
        using var response = await http.GetAsync($"fixtures?date={day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}&timezone=UTC", ct);
        await usage.RecordAsync(Header(response, "x-ratelimit-requests-remaining"), Header(response, "x-ratelimit-requests-limit"), !response.IsSuccessStatusCode, ct);
        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return Parse(doc.RootElement);
    }

    /// <summary>The answer → matches. A plan or quota problem comes back as 200 with "errors": it is raised so the log says why.</summary>
    public static IReadOnlyList<LiveMatch> Parse(JsonElement root)
    {
        if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object && errors.EnumerateObject().Any())
        {
            throw new HttpRequestException($"API-FOOTBALL refused the call: {errors.GetRawText()}");
        }
        if (!root.TryGetProperty("response", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        return list.EnumerateArray().Select(Read).OfType<LiveMatch>().ToList();
    }

    private static LiveMatch? Read(JsonElement item)
    {
        if (!item.TryGetProperty("fixture", out var f) || !item.TryGetProperty("teams", out var teams)
            || !DateTime.TryParse(Str(f, "date"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var kickoff))
        {
            return null;
        }
        f.TryGetProperty("status", out var s);
        var code = s.ValueKind == JsonValueKind.Object ? Str(s, "short") ?? "NS" : "NS";
        var elapsed = s.ValueKind == JsonValueKind.Object ? Int(s, "elapsed") : null;
        var extra = s.ValueKind == JsonValueKind.Object ? Int(s, "extra") : null;
        var state = StatusOf(code);
        var goals = item.TryGetProperty("goals", out var g) ? g : default;
        int? hs = state is FixtureStatus.Live or FixtureStatus.Finished && goals.ValueKind == JsonValueKind.Object ? Int(goals, "home") : null;
        int? aws = state is FixtureStatus.Live or FixtureStatus.Finished && goals.ValueKind == JsonValueKind.Object ? Int(goals, "away") : null;
        var league = item.TryGetProperty("league", out var l) ? Int(l, "id") ?? 0 : 0;
        return new LiveMatch(Long(f, "id") ?? 0, TeamName(teams, "home"), TeamName(teams, "away"), kickoff, state, hs, aws,
            state == FixtureStatus.Live ? (code == "HT" ? 45 : elapsed) : null, ClockOf(state, code, elapsed, extra), league);
    }

    /// <summary>API-FOOTBALL's short status → ours (not started → null: nothing to save yet).</summary>
    public static FixtureStatus? StatusOf(string code) => code switch
    {
        _ when Playing.Contains(code) => FixtureStatus.Live,
        _ when Over.Contains(code) => FixtureStatus.Finished,
        "PST" => FixtureStatus.Postponed,
        "CANC" or "ABD" => FixtureStatus.Cancelled,
        _ => null,
    };

    /// <summary>The clock text the site shows: "57'", "45+2'", "HT", "FT".</summary>
    public static string? ClockOf(FixtureStatus? state, string code, int? elapsed, int? extra) => state switch
    {
        FixtureStatus.Live when code == "HT" => "HT",
        FixtureStatus.Live when elapsed is { } e => extra is > 0 ? $"{e}+{extra}'" : $"{e}'",
        FixtureStatus.Finished => code == "FT" ? "FT" : code,
        _ => null,
    };

    private static string TeamName(JsonElement teams, string side) =>
        teams.TryGetProperty(side, out var t) ? Str(t, "name") ?? string.Empty : string.Empty;

    private static int? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) && int.TryParse(values.FirstOrDefault(), out var n) ? n : null;

    private static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static int? Int(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : null;

    private static long? Long(JsonElement e, string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var n) ? n : null;
}
