using SuperApp.Application.Abstractions.Services;
using SuperApp.Application.Common.Exceptions;

namespace SuperApp.Application.Features.Fantasy;

/* ---------- DTOs ---------- */

/// <summary>A pick's points so far in the live gameweek (multiplier 0 = on the bench, 2 = captain, 3 = triple captain).</summary>
public sealed record LivePickDto(long PlayerId, int Slot, int Multiplier, int BasePoints, int Points, int Minutes);

/// <summary>
/// GET /fantasy/{comp}/team/live — my points in the gameweek being played, before it is scored. Gameweek is null when
/// no gameweek is in play or my team starts after it. TotalPoints = scored points + these live points.
/// </summary>
public sealed record LiveTeamDto(int? Gameweek, int Points, int TransfersCost, int TotalPoints, IReadOnlyList<LivePickDto> Picks);

/// <summary>A row of the Super Malaab League: total and gameweek points include the gameweek in play.</summary>
public sealed record LeagueRowDto(int Rank, long TeamId, string Team, string Manager, int TotalPoints, int GameweekPoints, bool IsMe);

/// <summary>
/// GET /fantasy/{comp}/league — the Super Malaab League (every team of the season). Gameweek is the one in play
/// (Live = true) or the last scored one.
/// </summary>
public sealed record SuperLeagueDto(int? Gameweek, bool Live, int Managers, int? MyRank, IReadOnlyList<LeagueRowDto> Rows);

/* ---------- Reading ---------- */

/// <summary>A gameweek whose deadline has passed but which is not scored yet.</summary>
public sealed record LiveGameweek(long Id, int Number);

/// <summary>A team of the season with its scored total and the points of the last scored gameweek.</summary>
public sealed record LeagueTeam(long TeamId, Guid UserId, string Team, string Manager, int TotalPoints, int LastPoints);

public interface IFantasyLiveRepository
{
    /// <summary>The latest gameweek of the season past its deadline and not scored yet (null = none in play).</summary>
    Task<LiveGameweek?> LiveGameweekAsync(long seasonId, CancellationToken ct);

    /// <summary>The number of the last scored gameweek (null = none yet).</summary>
    Task<int?> LastScoredAsync(long seasonId, CancellationToken ct);

    /// <summary>
    /// Each team's squad for the live gameweek: its picks for it, or its latest earlier picks (read only, nothing is
    /// copied). Teams that start after it are left out. <paramref name="teamId"/> limits it to one team.
    /// </summary>
    Task<IReadOnlyList<TeamToScore>> LiveTeamsAsync(long seasonId, LiveGameweek gameweek, long? teamId, CancellationToken ct);

    Task<IReadOnlyList<LeagueTeam>> LeagueTeamsAsync(long seasonId, CancellationToken ct);
}

/* ---------- Service ---------- */

public interface IFantasyLiveService
{
    Task<LiveTeamDto> MyLiveAsync(string competition, CancellationToken ct);

    Task<SuperLeagueDto> LeagueAsync(string competition, CancellationToken ct);
}

/// <summary>
/// Live fantasy points (like the official game): while a gameweek is played, each team's points so far come from the
/// player statistics the sync writes after every match, before the scoring job adds them for good. Also the table of
/// the Super Malaab League, which every team is in.
/// </summary>
public sealed class FantasyLiveService(
    IFantasyTeamRepository teams,
    IFantasyLiveRepository live,
    IFantasyScoringRepository scoring,
    ICurrentUser currentUser,
    IClock clock) : IFantasyLiveService
{
    private const int TableSize = 100;

    public async Task<LiveTeamDto> MyLiveAsync(string competition, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new UnauthorizedException();
        var season = await SeasonAsync(competition, ct);
        var team = await teams.TeamAsync(userId, season.SeasonId, ct) ?? throw new NotFoundException("You have no team in this league yet.", "no_team");
        var gameweek = await live.LiveGameweekAsync(season.SeasonId, ct);
        var squads = gameweek is null ? [] : await live.LiveTeamsAsync(season.SeasonId, gameweek, team.Id, ct);
        var squad = squads.Count > 0 ? squads[0] : null;
        if (gameweek is null || squad is null)
        {
            return new LiveTeamDto(null, 0, 0, team.TotalPoints, []);
        }
        var players = await scoring.PlayerTotalsAsync(gameweek.Id, ct);
        var score = FantasyScoring.LivePoints(squad.Picks, players, squad.Chip);
        var picks = score.Picks.Select(p => new LivePickDto(p.PlayerId, p.Slot, p.Multiplier, p.BasePoints, p.Points,
            players.TryGetValue(p.PlayerId, out var g) ? g.Minutes : 0)).ToList();
        var net = score.Total - squad.TransfersCost;
        return new LiveTeamDto(gameweek.Number, net, squad.TransfersCost, team.TotalPoints + net, picks);
    }

    public async Task<SuperLeagueDto> LeagueAsync(string competition, CancellationToken ct)
    {
        var season = await SeasonAsync(competition, ct);
        var all = await live.LeagueTeamsAsync(season.SeasonId, ct);
        var gameweek = await live.LiveGameweekAsync(season.SeasonId, ct);
        var livePoints = gameweek is null ? new Dictionary<long, int>() : await LivePointsAsync(season.SeasonId, gameweek, ct);
        var rows = all.Select(t => (Team: t, Gw: gameweek is null ? t.LastPoints : livePoints.GetValueOrDefault(t.TeamId), Total: t.TotalPoints + livePoints.GetValueOrDefault(t.TeamId)))
            .OrderByDescending(r => r.Total).ThenByDescending(r => r.Gw).ThenBy(r => r.Team.TeamId).ToList();
        var me = currentUser.UserId;
        var ranked = new List<LeagueRowDto>(rows.Count);
        for (var i = 0; i < rows.Count; i++)
        {
            var rank = i > 0 && rows[i].Total == rows[i - 1].Total ? ranked[i - 1].Rank : i + 1;
            ranked.Add(new LeagueRowDto(rank, rows[i].Team.TeamId, rows[i].Team.Team, rows[i].Team.Manager, rows[i].Total, rows[i].Gw, rows[i].Team.UserId == me));
        }
        var number = gameweek?.Number ?? await live.LastScoredAsync(season.SeasonId, ct);
        return new SuperLeagueDto(number, gameweek is not null, ranked.Count, ranked.FirstOrDefault(r => r.IsMe)?.Rank,
            ranked.Where((r, i) => i < TableSize || r.IsMe).ToList());
    }

    /// <summary>Every team's net points so far in the live gameweek.</summary>
    private async Task<Dictionary<long, int>> LivePointsAsync(long seasonId, LiveGameweek gameweek, CancellationToken ct)
    {
        var players = await scoring.PlayerTotalsAsync(gameweek.Id, ct);
        var squads = await live.LiveTeamsAsync(seasonId, gameweek, null, ct);
        return squads.ToDictionary(s => s.TeamId, s => FantasyScoring.LivePoints(s.Picks, players, s.Chip).Total - s.TransfersCost);
    }

    private async Task<SeasonInfo> SeasonAsync(string competition, CancellationToken ct) =>
        await teams.SeasonAsync(competition.ToUpperInvariant(), clock.UtcNow, ct) ?? throw new NotFoundException("This league has no season yet.", "no_season");
}
