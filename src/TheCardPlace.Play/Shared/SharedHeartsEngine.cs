using System.Text.Json;
using TheCardPlace.Core;
using TheCardPlace.Hearts;
using TheCardPlace.Rules;

namespace TheCardPlace.Play.Shared;

/// <summary>
/// Hearts run by the shared rules (web/hearts/js), for the table driver. It decides nothing. It
/// passes actions to the rules and, after each one, fills in <see cref="HeartsState"/> from what
/// the viewer's seat may see: everyone else's hand is the right number of blank cards. The same
/// view is what an online table sends, so the screen can't come to depend on anything more.
///
/// One engine runs one table at a time: <see cref="CreateTable"/> starts a new one, and the state
/// from the table before it is refused.
/// </summary>
public sealed class SharedHeartsEngine : IGameEngine<HeartsState, HeartsAction>
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly int _viewer;
    private readonly Func<double>? _random;
    private RandomSource _rng = new();
    private SharedRules _rules = null!;
    private HeartsState _state = null!;
    private int _heard;
    private LegalMoves? _legal;

    /// <param name="viewer">The seat the state is drawn for.</param>
    /// <param name="random">For tests that need particular cards. Left out, the driver's generator is used.</param>
    public SharedHeartsEngine(int viewer, Func<double>? random = null)
    {
        _viewer = viewer;
        _random = random;
    }

    /// <summary>The table's rules, for tests that break them on purpose.</summary>
    internal SharedRules Table => _rules;

    public HeartsState CreateTable(HeartsConfig config)
    {
        var rules = new SharedRules("hearts", random: _random ?? (() => _rng.NextUnit()));
        rules.Create(JsonSerializer.Serialize(new
        {
            names = config.Names,
            pointsToWin = config.PointsToWin,
            difficulty = config.Difficulty.ToString().ToLowerInvariant(),
        }), Seated(config));
        _rules = rules;
        _heard = -1;
        _state = new HeartsState { Config = config };
        Refresh();
        return _state;
    }

    /// A person in seat 0 and the computer in the rest, except where the config says.
    private static string? Seated(HeartsConfig config) => config.Occupants is not { } who ? null
        : JsonSerializer.Serialize(Enumerable.Range(0, HeartsGame.Seats).Select(i =>
            (i < who.Count ? who[i] : i == 0 ? Occupant.Human : Occupant.Bot) == Occupant.Human ? "human" : "bot"));

    /// <summary>
    /// Plays a throwaway deal, so the first real table opens at once: the JavaScript engine is slow
    /// the first time it runs. Call it away from the UI thread.
    /// </summary>
    public static void WarmUp()
    {
        var engine = new SharedHeartsEngine(viewer: 0);
        var state = engine.CreateTable(new HeartsConfig { Occupants = [Occupant.Bot] });
        var rng = new RandomSource();
        engine.Apply(state, 0, new HeartsAction.Start(), rng);
        for (var i = 0; i < 8 && engine.SeatToAct(state) is int seat; i++)
            engine.Apply(state, seat, engine.Decide(state, seat, rng)!, rng);
        if (state.Phase == HeartsPhase.Play) engine.WhyNot(default);
        engine.Say("status");
        engine.Say("hand");
    }

    public int Seats(HeartsState state) => state.Players.Count;
    public Occupant OccupantOf(HeartsState state, int seat) => state.Players[seat].Occupant;
    public EventLog Log(HeartsState state) => state.Log;

    public int? SeatToAct(HeartsState state)
    {
        Check(state);
        return _rules.SeatToAct is >= 0 and var seat ? seat : null;
    }

    public ActionResult Apply(HeartsState state, int seat, HeartsAction action, RandomSource rng)
    {
        Check(state);
        _rng = rng;
        var answer = Read<Answer>(_rules.Apply(seat, Write(action)));
        if (answer.Fatal) return ActionResult.Faulted(answer.Reason ?? "the game cannot continue");
        if (!answer.Ok) return ActionResult.Refused(answer.Reason ?? "that was refused");
        Refresh();
        return ActionResult.Ok;
    }

    public HeartsAction? Decide(HeartsState state, int seat, RandomSource rng)
    {
        Check(state);
        _rng = rng;
        return Read<WireAction?>(_rules.Decide(seat)) switch
        {
            { Type: "pass", Cards: { } cards } => new HeartsAction.Pass(cards.Select(CardOf).ToList()),
            { Type: "play", Card: { } card } => new HeartsAction.Play(CardOf(card)),
            _ => null,
        };
    }

    /// The pace is waited before a computer's card. A computer's pass goes through at once.
    public bool PausesBefore(HeartsState state, HeartsAction action) => action is HeartsAction.Play;

    // ---- what the screen asks ----

    /// <summary>Why the viewer can't play a card they hold, in the rule's words; null when they can.</summary>
    public string? WhyNot(Card card)
    {
        _legal ??= Read<LegalMoves>(_rules.Legal(_viewer));
        if (_legal.Cards.Contains(card.Id)) return null;
        return _legal.Refusals.GetValueOrDefault(card.Id, "not your turn");
    }

    public bool CanDeal => _rules.CanDeal;

    /// <summary>A review sentence or the status line for the viewer, by its name in words.js.</summary>
    public string Say(string which) => _rules.Say(which, _viewer);

    /// <summary>The table as another seat sees it, for tests that play a remote seat.</summary>
    internal HeartsState SeenBy(int seat)
    {
        var state = new HeartsState { Config = _state.Config };
        Fill(state, seat);
        return state;
    }

    // ---- filling in the state ----

    private void Check(HeartsState state)
    {
        if (!ReferenceEquals(state, _state)) throw new InvalidOperationException("that state is from another table");
    }

    private void Refresh()
    {
        _legal = null;
        Fill(_state, _viewer);
        var heard = Read<Heard>(_rules.Events(_viewer, _heard));
        // All of them are read before any is kept, so one that can't be read loses none.
        var events = heard.Events.Select(e => (Kind: Enum.Parse<EventKind>(e.Kind, ignoreCase: true), e.Text, e.Seat,
            Cards: e.Card is { } c ? new[] { CardOf(c) } : null)).ToList();
        _heard = heard.Next;
        // A "you" line was written for this seat alone.
        foreach (var e in events) _state.Log.Add(e.Kind, e.Text, e.Seat, e.Cards, e.Kind == EventKind.You ? _viewer : null);
    }

    private void Fill(HeartsState state, int seat)
    {
        var v = Read<View>(_rules.View(seat));
        state.Phase = Enum.Parse<HeartsPhase>(v.Phase, ignoreCase: true);
        state.Players = v.Players.Select(p => new HeartsPlayer
        {
            Index = p.Index,
            Name = p.Name,
            Occupant = p.Occupant == "human" ? Occupant.Human : Occupant.Bot,
            Hand = p.Hand.Select(CardOf).ToList(),
            Taken = p.Taken.Select(CardOf).ToList(),
            Score = p.Score,
            HandPoints = p.HandPoints,
        }).ToList();
        state.DealNumber = v.DealNumber;
        state.PassDirection = Direction(v.PassDir);
        // Who has passed is public. What they passed is not, so the lists are empty.
        state.Passing = v.PassedIn.Select(passed => passed ? new List<Card>() : null).ToList();
        state.Received = v.Players.Select(p => p.Index == seat ? v.Received?.Select(CardOf).ToList() : null).ToList();
        state.Turn = v.Turn;
        state.Leader = v.Leader;
        state.Trick = Plays(v.Trick);
        state.TricksPlayed = v.TricksPlayed;
        state.HeartsBroken = v.HeartsBroken;
        state.LastTrick = v.LastTrick is { } lt ? new HeartsLastTrick(Plays(lt.Cards), lt.Winner, lt.Points) : null;
        state.History = v.History.Select(h => new HeartsHandRecord
        {
            Deal = h.Deal,
            PassDirection = Direction(h.PassDir),
            Points = h.Points,
            Shooter = h.Shooter < 0 ? null : h.Shooter,
            Scores = h.Scores,
        }).ToList();
        state.Winner = v.Winner < 0 ? null : v.Winner;
    }

    private static List<HeartsTrickPlay> Plays(List<WirePlay> plays) =>
        plays.Select(t => new HeartsTrickPlay(t.Seat, CardOf(t.Card))).ToList();

    private static HeartsPassDirection Direction(string s) => Enum.Parse<HeartsPassDirection>(s, ignoreCase: true);

    /// A card that can't be seen has no id, and becomes a blank one.
    private static Card CardOf(WireCard card) => card.Id is { } id ? CardOf(id) : default;

    private static Card CardOf(string id) =>
        Cards.TryGetValue(id, out var card) ? card : throw new JsonException($"there is no card {id}");

    private static readonly Dictionary<string, Card> Cards = Card.FullDeck.ToDictionary(c => c.Id);

    private static string Write(HeartsAction action) => JsonSerializer.Serialize(action switch
    {
        HeartsAction.Start => new WireAction("start"),
        HeartsAction.NextHand => new WireAction("nextHand"),
        HeartsAction.Pass p => new WireAction("pass", Cards: p.Cards.Select(c => c.Id).ToList()),
        HeartsAction.Play p => new WireAction("play", Card: p.Card.Id),
        _ => new WireAction("unknown"),
    }, Web);

    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Web)!;

    // ---- the JSON, as view.js and host.js write it ----

    private sealed record WireAction(string Type, string? Card = null, List<string>? Cards = null);
    private sealed record Answer(bool Ok, string? Reason, bool Fatal);
    private sealed record LegalMoves(HashSet<string> Cards, Dictionary<string, string> Refusals);
    private sealed record WireEvent(string Kind, string Text, int? Seat, string? Card);
    private sealed record Heard(List<WireEvent> Events, int Next);
    private sealed record WireCard(string? Id);
    private sealed record WirePlay(int Seat, WireCard Card);
    private sealed record WireTrick(List<WirePlay> Cards, int Winner, int Points);
    private sealed record WireHand(int Deal, string PassDir, List<int> Points, int Shooter, List<int> Scores);
    private sealed record WirePlayer(int Index, string Name, string Occupant, int Score, int HandPoints, List<WireCard> Hand, List<WireCard> Taken);
    private sealed record View(string Phase, List<WirePlayer> Players, int Turn, int Leader, int DealNumber, string PassDir,
        List<bool> PassedIn, List<WireCard>? Received, List<WirePlay> Trick, int TricksPlayed, bool HeartsBroken,
        WireTrick? LastTrick, List<WireHand> History, int Winner);
}
