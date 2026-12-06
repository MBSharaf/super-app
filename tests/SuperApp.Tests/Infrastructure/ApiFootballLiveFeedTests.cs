using System.Text.Json;
using Shouldly;
using SuperApp.Domain.Enums;
using SuperApp.Infrastructure.Football;

namespace SuperApp.Tests.Infrastructure;

/// <summary>FotMob closed its API on 2026-12-01 (401): results and live scores come from API-FOOTBALL's day list.</summary>
public sealed class ApiFootballLiveFeedTests
{
    private const string Day = """
        {"get":"fixtures","errors":[],"results":3,"response":[
          {"fixture":{"id":1001,"date":"2026-12-05T17:00:00+00:00","status":{"long":"Match Finished","short":"FT","elapsed":90,"extra":null}},
           "league":{"id":233,"season":2026},"teams":{"home":{"id":1,"name":"Al Ahly"},"away":{"id":2,"name":"Pyramids FC"}},"goals":{"home":2,"away":1}},
          {"fixture":{"id":1002,"date":"2026-12-05T19:00:00+00:00","status":{"long":"Second Half","short":"2H","elapsed":90,"extra":3}},
           "league":{"id":140,"season":2026},"teams":{"home":{"id":3,"name":"Real Madrid"},"away":{"id":4,"name":"Getafe"}},"goals":{"home":0,"away":0}},
          {"fixture":{"id":1003,"date":"2026-12-05T21:00:00+00:00","status":{"long":"Not Started","short":"NS","elapsed":null,"extra":null}},
           "league":{"id":135,"season":2026},"teams":{"home":{"id":5,"name":"Inter"},"away":{"id":6,"name":"Milan"}},"goals":{"home":null,"away":null}}]}
        """;

    private static IReadOnlyList<LiveMatch> Parsed(string json) { using var doc = JsonDocument.Parse(json); return ApiFootballLiveFeed.Parse(doc.RootElement); }

    [Fact]
    public void Day_list_gives_results_live_clock_and_not_started()
    {
        var list = Parsed(Day);
        var ahly = list.Single(m => m.Id == 1001);
        (ahly.Status, ahly.HomeGoals, ahly.AwayGoals, ahly.Clock, ahly.LeagueId).ShouldBe((FixtureStatus.Finished, 2, 1, "FT", 233));
        ahly.KickoffUtc.ShouldBe(new DateTime(2026, 12, 5, 17, 0, 0, DateTimeKind.Utc));
        var real = list.Single(m => m.Id == 1002);
        (real.Status, real.Minute, real.Clock).ShouldBe((FixtureStatus.Live, 90, "90+3'"));
        var later = list.Single(m => m.Id == 1003);
        (later.Status, later.HomeGoals).ShouldBe((null, null));
    }

    [Fact]
    public void A_refused_call_is_raised_not_read_as_an_empty_day() =>
        Should.Throw<HttpRequestException>(() => Parsed("""{"errors":{"plan":"Free plans do not have access to this season"},"response":[]}"""));

    [Theory]
    [InlineData("HT", FixtureStatus.Live)]
    [InlineData("PEN", FixtureStatus.Finished)]
    [InlineData("PST", FixtureStatus.Postponed)]
    [InlineData("CANC", FixtureStatus.Cancelled)]
    [InlineData("TBD", null)]
    public void Short_status_maps_to_ours(string code, FixtureStatus? expected) => ApiFootballLiveFeed.StatusOf(code).ShouldBe(expected);

    [Fact]
    public void Its_names_pair_with_our_fixtures()
    {
        var ours = new List<LiveMatcher.Ours> { new(7, "Al Ahly SC", "Pyramids", new DateTime(2026, 12, 5, 17, 0, 0, DateTimeKind.Utc)) };
        LiveMatcher.Pair(ours, Parsed(Day))[7].Id.ShouldBe(1001);
    }
}
