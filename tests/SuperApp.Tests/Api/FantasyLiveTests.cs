using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using SuperApp.Domain.Entities.Fantasy;
using SuperApp.Domain.Enums;

namespace SuperApp.Tests.Api;

/// <summary>Live points while a gameweek is played, and the Super Malaab League table (own database: gameweek 9 moves into the past).</summary>
[Trait("Category", "Database")]
public sealed class FantasyLiveTests(FantasyApiFactory api) : IClassFixture<FantasyApiFactory>
{
    private readonly PartnerKit kit = new(api);

    [Fact]
    public async Task Points_show_while_the_gameweek_is_played_and_the_team_is_in_the_Super_Malaab_League()
    {
        await api.EnsureSyncedAsync();
        var (client, _) = await kit.PersonAsync(partner: false);
        var boot = (await client.GetAsync("/api/v1/fantasy/EPL/bootstrap")).Body.Data();
        var squad = FantasyKit.CheapSquad(boot).Select(p => p.Id()).ToList();
        var team = (await client.PostAsync("/api/v1/fantasy/EPL/team", new { name = "Live Lions", picks = squad })).Body.Data();
        var picks = team.GetProperty("picks").EnumerateArray().ToList();
        var captain = picks.Single(p => p.GetProperty("isCaptain").GetBoolean()).GetProperty("playerId").GetInt64();
        var starters = picks.Where(p => p.GetProperty("slot").GetInt32() <= 11).Select(p => p.GetProperty("playerId").GetInt64()).ToList();
        var open = team.GetProperty("gameweek").GetInt32();

        (await client.GetAsync("/api/v1/fantasy/EPL/team/live")).Body.Data().GetProperty("gameweek").ValueKind.ShouldBe(JsonValueKind.Null);

        await StartGameweekAsync(open, starters, captain);
        var live = (await client.GetAsync("/api/v1/fantasy/EPL/team/live")).Body.Data();
        live.GetProperty("gameweek").GetInt32().ShouldBe(open);
        live.GetProperty("points").GetInt32().ShouldBe(10 * 2 + 2 * 6);   // nothing is scored yet, the captain's goal is doubled
        live.GetProperty("picks").EnumerateArray().Count(p => p.GetProperty("multiplier").GetInt32() == 0).ShouldBe(4);

        var league = await client.GetAsync("/api/v1/fantasy/EPL/league");
        league.Status.ShouldBe(HttpStatusCode.OK);
        var me = league.Body.Data().GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("isMe").GetBoolean());
        me.GetProperty("totalPoints").GetInt32().ShouldBe(32);
        me.GetProperty("gameweekPoints").GetInt32().ShouldBe(32);
        league.Body.Data().GetProperty("live").GetBoolean().ShouldBeTrue();
    }

    /// <summary>The team's first gameweek kicks off: deadline passed, every starter has played 90 minutes, the captain scored.</summary>
    private Task<int> StartGameweekAsync(int number, List<long> starters, long captain) => api.DbAsync(async db =>
    {
        var gameweek = await db.Set<Gameweek>().Include(g => g.Fixtures).SingleAsync(g => g.Number == number && g.Season.IsCurrent && g.Season.Competition.Key == "EPL");
        gameweek.Deadline = DateTime.UtcNow.AddMinutes(-30);
        gameweek.Status = GameweekStatus.Live;
        var clubs = await db.Set<Player>().Where(p => starters.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.ClubId);
        foreach (var id in starters)
        {
            var fixture = gameweek.Fixtures.First(f => f.HomeClubId == clubs[id] || f.AwayClubId == clubs[id]);
            var goal = id == captain;
            db.Set<PlayerFixtureStat>().Add(new PlayerFixtureStat { PlayerId = id, FixtureId = fixture.Id, Minutes = 90, Goals = (byte)(goal ? 1 : 0), Points = (short)(goal ? 6 : 2) });
        }
        return await db.SaveChangesAsync();
    });
}
