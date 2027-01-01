using System.Text.Json;
using System.Text.Json.Nodes;

namespace TheCardPlace.Rules.Tests;

public class SharedRulesTests
{
    private static string Conformance(string file) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "conformance", file));

    public static TheoryData<string> Games()
    {
        var data = new TheoryData<string>();
        foreach (var game in JsonNode.Parse(Conformance("games.json"))!.AsArray()) data.Add(game!.ToJsonString());
        return data;
    }

    /// <summary>The same seeded games as Node and the iOS app, word for word and card for card.</summary>
    [Theory]
    [MemberData(nameof(Games))]
    public void A_recorded_game_comes_out_the_same(string caseJson)
    {
        var game = JsonNode.Parse(caseJson)!.AsObject();
        var expected = game["expect"]!.ToJsonString();
        game.Remove("expect");
        var rules = new SharedRules(game["game"]!.GetValue<string>());
        rules.Engine.Execute(Conformance("play.js"));
        Assert.Equal(expected, rules.Engine.Invoke("playConformanceGame", game.ToJsonString()).ToString());
    }

    [Fact]
    public void Every_game_is_recorded() =>
        Assert.Equal(5, JsonNode.Parse(Conformance("games.json"))!.AsArray().Select(g => g!["game"]!.GetValue<string>()).Distinct().Count());

    private static SharedRules Hearts(int? seed = 5)
    {
        var rules = new SharedRules("hearts", seed);
        rules.Create("""{"names":["Ann","Bob","Cy","Di"]}""");
        return rules;
    }

    [Fact]
    public void A_refusal_says_why_and_changes_nothing()
    {
        var rules = Hearts();
        rules.Apply(0, """{"type":"start"}""");
        var before = rules.Save();
        using var answer = JsonDocument.Parse(rules.Apply(0, """{"type":"pass","cards":["2C"]}"""));
        Assert.False(answer.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("pass exactly 3 cards", answer.RootElement.GetProperty("reason").GetString());
        Assert.Equal(before, rules.Save());
    }

    [Fact]
    public void A_seat_sees_its_own_cards_and_nobody_elses()
    {
        var rules = Hearts();
        rules.Apply(0, """{"type":"start"}""");
        var players = JsonNode.Parse(rules.View(2))!["players"]!.AsArray();
        for (var seat = 0; seat < 4; seat++)
            foreach (var card in players[seat]!["hand"]!.AsArray())
                Assert.Equal(seat == 2, card!["id"] is not null);
    }

    [Fact]
    public void Nothing_is_heard_twice()
    {
        var rules = new SharedRules("euchre", 5);
        rules.Create("""{"names":["Ann","Bob","Cy","Di"]}""");
        rules.Apply(0, """{"type":"start"}""");
        var first = JsonNode.Parse(rules.Events(0, -1))!;
        Assert.NotEmpty(first["events"]!.AsArray());
        Assert.Empty(JsonNode.Parse(rules.Events(0, first["next"]!.GetValue<int>()))!["events"]!.AsArray());
    }

    [Fact]
    public void Real_play_is_not_seeded()
    {
        string Deal() { var r = Hearts(null); r.Apply(0, """{"type":"start"}"""); return r.Save(); }
        Assert.NotEqual(Deal(), Deal());
    }
}
