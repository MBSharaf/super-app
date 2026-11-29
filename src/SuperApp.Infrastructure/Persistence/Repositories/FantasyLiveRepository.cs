using Microsoft.EntityFrameworkCore;
using SuperApp.Application.Abstractions.Services;
using SuperApp.Application.Features.Fantasy;
using SuperApp.Domain.Entities.Fantasy;

namespace SuperApp.Infrastructure.Persistence.Repositories;

/// <summary>Reads for live fantasy points and the Super Malaab League (nothing is written).</summary>
public sealed class FantasyLiveRepository(AppDbContext db, IClock clock) : IFantasyLiveRepository
{
    public Task<LiveGameweek?> LiveGameweekAsync(long seasonId, CancellationToken ct) =>
        db.Set<Gameweek>().AsNoTracking().Where(g => g.SeasonId == seasonId && g.ScoredAt == null && g.Deadline <= clock.UtcNow)
            .OrderByDescending(g => g.Number).Select(g => new LiveGameweek(g.Id, g.Number)).FirstOrDefaultAsync(ct);

    public Task<int?> LastScoredAsync(long seasonId, CancellationToken ct) =>
        db.Set<Gameweek>().Where(g => g.SeasonId == seasonId && g.ScoredAt != null).OrderByDescending(g => g.Number)
            .Select(g => (int?)g.Number).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<TeamToScore>> LiveTeamsAsync(long seasonId, LiveGameweek gameweek, long? teamId, CancellationToken ct)
    {
        // Each team's latest gameweek with picks, up to the live one
        var latest = await db.Set<Pick>().Where(p => p.Team.SeasonId == seasonId && p.Gameweek.Number <= gameweek.Number && (teamId == null || p.TeamId == teamId))
            .GroupBy(p => p.TeamId).Select(g => new { TeamId = g.Key, Number = g.Max(p => p.Gameweek.Number) }).ToListAsync(ct);
        if (latest.Count == 0)
        {
            return [];
        }
        var wanted = latest.ToDictionary(x => x.TeamId, x => (int)x.Number);
        var picks = (await db.Set<Pick>().AsNoTracking().Where(p => p.Team.SeasonId == seasonId && wanted.Keys.Contains(p.TeamId) && p.Gameweek.Number <= gameweek.Number)
                .Select(p => new { p.TeamId, p.Team.UserId, Number = (int)p.Gameweek.Number, p.PlayerId, p.Slot, p.Player.Position, p.IsCaptain, p.IsViceCaptain }).ToListAsync(ct))
            .Where(p => wanted[p.TeamId] == p.Number).ToList();
        var rows = await db.Set<TeamGameweekPoint>().AsNoTracking().Where(r => r.GameweekId == gameweek.Id && wanted.Keys.Contains(r.TeamId))
            .ToDictionaryAsync(r => r.TeamId, r => (r.ChipPlayed, (int)r.TransfersCost), ct);
        return picks.GroupBy(p => (p.TeamId, p.UserId)).Select(g =>
        {
            var (chip, cost) = rows.GetValueOrDefault(g.Key.TeamId);
            var scoring = g.Select(p => new ScoringPick(p.PlayerId, p.Slot, p.Position, p.IsCaptain, p.IsViceCaptain)).ToList();
            return new TeamToScore(g.Key.TeamId, g.Key.UserId, scoring, chip, cost);
        }).ToList();
    }

    public async Task<IReadOnlyList<LeagueTeam>> LeagueTeamsAsync(long seasonId, CancellationToken ct)
    {
        var last = await db.Set<Gameweek>().Where(g => g.SeasonId == seasonId && g.ScoredAt != null).OrderByDescending(g => g.Number)
            .Select(g => (long?)g.Id).FirstOrDefaultAsync(ct);
        var teams = await db.Set<FantasyTeam>().AsNoTracking().Where(t => t.SeasonId == seasonId)
            .Select(t => new
            {
                t.Id, t.UserId, t.Name, t.User.FullName, t.TotalPoints,
                Last = t.GameweekPoints.Where(p => p.GameweekId == last).Select(p => (int)p.Points).FirstOrDefault(),
            }).ToListAsync(ct);
        return teams.Select(t => new LeagueTeam(t.Id, t.UserId, t.Name, Short(t.FullName), t.TotalPoints, t.Last)).ToList();
    }

    /// <summary>"Karim Adel" → "Karim A." (other managers' full names are not shown).</summary>
    private static string Short(string fullName)
    {
        var parts = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch { 0 => "Manager", 1 => parts[0], _ => $"{parts[0]} {parts[^1][0]}." };
    }
}
